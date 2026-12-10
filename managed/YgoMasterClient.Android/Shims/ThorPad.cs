using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using IL2CPP;

namespace YgoMasterClient
{
    /// <summary>
    /// Controller support for the Thor's built-in pad (and other Android gamepads).
    ///
    /// Master Duel's console UI (YgomSystem.UI.SelectorManager: focus cursor, D-pad navigation, button
    /// prompts) ships in the Android build but is switched off (SelectorManager.useGamePadInput), and its
    /// pad class (GamePad_Android : GamePad_Mobile) reads Unity's Input System, which the Android build
    /// never starts (0 devices). Unity's legacy Input does see the pad (JoystickButtonN, arrow keys, the
    /// PCPad1_Axis_* axes of the game's InputManager), so GamePad_Mobile's UpdateFrame/GetKey/GetKeyDown/
    /// GetAnalog are hooked to read legacy Input instead. Ticked once per frame from the EventSystem.Update hook.
    ///
    /// D-pad focus moves on the mobile layouts are fixed up by PadNav (see there).
    ///
    /// Data/pad-swap-ab.flag: right face button = accept (Nintendo layout). Data/pad-debug.flag: log focus
    /// moves, and R3 dumps every focusable item of the screen.
    /// </summary>
    static unsafe class ThorPad
    {
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        static extern void il2cpp_field_static_get_value(IntPtr field, void* value);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate byte Del_GetKeyInt(int key, IntPtr method);

        delegate void Del_UpdateFrame(IntPtr thisPtr, IntPtr method);
        delegate bool Del_GetKey(IntPtr thisPtr, int type, IntPtr method);
        delegate float Del_GetAnalog(IntPtr thisPtr, int type, IntPtr method);

        static Hook<Del_UpdateFrame> hookUpdateFrame;
        static Hook<Del_GetKey> hookGetKey;
        static Hook<Del_GetKey> hookGetKeyDown;
        static Hook<Del_GetAnalog> hookGetAnalog;

        static Del_GetKeyInt getKeyInt;
        static IL2Method mGetAxisRaw;
        static IL2Method mGetCurrentItem;

        static bool initDone, initOk, debug;
        static string step;
        static IntPtr fUseGamePad;
        static IntPtr lastItem;

        // GamePad button type (YgomSystem.GamePad.BUTTON_*) -> Unity legacy KeyCodes (any of them)
        static readonly Dictionary<int, int[]> buttonKeys = new Dictionary<int, int[]>();
        static readonly Dictionary<int, bool> held = new Dictionary<int, bool>();
        static readonly Dictionary<int, bool> pressed = new Dictionary<int, bool>();

        // GamePad.ANALOG_* -> value this frame (sticks: up/right positive)
        static readonly Dictionary<int, float> analog = new Dictionary<int, float>();
        static int analogLX = -1, analogLY = -1, analogRX = -1, analogRY = -1, analogL2 = -1, analogR2 = -1;
        static int buttonR3 = -1, buttonL2 = -1, buttonR2 = -1, buttonUp = -1, buttonDown = -1, buttonLeft = -1, buttonRight = -1;
        const float StickDeadZone = 0.2f;
        const float StickAsDpad = 0.5f;

        // Unity KeyCode values
        const int JoystickButton0 = 330;
        const int UpArrow = 273, DownArrow = 274, RightArrow = 275, LeftArrow = 276;

        static int GamePadConst(IL2Class gamePad, string name)
        {
            int v = -1;
            il2cpp_field_static_get_value(gamePad.GetField(name).ptr, &v);
            return v;
        }

        static void Init()
        {
            initDone = true;
            step = "classes";
            IL2Assembly game = Assembler.GetAssembly("Assembly-CSharp");
            IL2Class gamePad = game.GetClass("GamePad", "YgomSystem");
            IL2Class mobile = game.GetClass("GamePad_Mobile", "YgomSystem");
            IL2Class sm = game.GetClass("SelectorManager", "YgomSystem.UI");
            fUseGamePad = sm.GetField("useGamePadInput").ptr;
            mGetCurrentItem = sm.GetMethod("GetCurrentItem");

            step = "legacy input";
            IL2Class input = Assembler.GetAssembly("UnityEngine.InputLegacyModule").GetClass("Input", "UnityEngine");
            getKeyInt = Marshal.GetDelegateForFunctionPointer<Del_GetKeyInt>(*(IntPtr*)input.GetMethod("GetKeyInt").ptr);
            mGetAxisRaw = input.GetMethod("GetAxisRaw");

            // Positional mapping (Android BUTTON_A = bottom face button, as the Thor's key layout reports it)
            step = "map";
            Map(GamePadConst(gamePad, "BUTTON_RDOWN"), JoystickButton0 + 0);
            Map(GamePadConst(gamePad, "BUTTON_RRIGHT"), JoystickButton0 + 1);
            Map(GamePadConst(gamePad, "BUTTON_RUP"), JoystickButton0 + 2);
            Map(GamePadConst(gamePad, "BUTTON_RLEFT"), JoystickButton0 + 3);
            Map(GamePadConst(gamePad, "BUTTON_L1"), JoystickButton0 + 4);
            Map(GamePadConst(gamePad, "BUTTON_R1"), JoystickButton0 + 5);
            Map(GamePadConst(gamePad, "BUTTON_L2"), JoystickButton0 + 6);
            Map(GamePadConst(gamePad, "BUTTON_R2"), JoystickButton0 + 7);
            Map(GamePadConst(gamePad, "BUTTON_L3"), JoystickButton0 + 8);
            Map(GamePadConst(gamePad, "BUTTON_R3"), JoystickButton0 + 9);
            Map(GamePadConst(gamePad, "BUTTON_OPTION1"), JoystickButton0 + 10);// Start
            Map(GamePadConst(gamePad, "BUTTON_OPTION2"), JoystickButton0 + 11);// Select
            Map(GamePadConst(gamePad, "BUTTON_UP"), UpArrow);
            Map(GamePadConst(gamePad, "BUTTON_DOWN"), DownArrow);
            Map(GamePadConst(gamePad, "BUTTON_LEFT"), LeftArrow);
            Map(GamePadConst(gamePad, "BUTTON_RIGHT"), RightArrow);
            // Accept/Cancel are queried as functional buttons (SelectorManager key config: Accept=FUNC_DECISION,
            // Cancel=FUNC_CANCEL). Default: bottom = accept, right = back (Xbox/PlayStation positions, matching
            // the PlayStation glyphs the game shows). Data/pad-swap-ab.flag swaps them (Nintendo: right = accept).
            bool swap = File.Exists(Path.Combine(Program.DataDir, "pad-swap-ab.flag"));
            Map(GamePadConst(gamePad, "BUTTON_FUNC_DECISION"), JoystickButton0 + (swap ? 1 : 0));
            Map(GamePadConst(gamePad, "BUTTON_FUNC_CANCEL"), JoystickButton0 + (swap ? 0 : 1));

            analogLX = GamePadConst(gamePad, "ANALOG_L_X");
            analogLY = GamePadConst(gamePad, "ANALOG_L_Y");
            analogRX = GamePadConst(gamePad, "ANALOG_R_X");
            analogRY = GamePadConst(gamePad, "ANALOG_R_Y");
            analogL2 = GamePadConst(gamePad, "ANALOG_L2");
            analogR2 = GamePadConst(gamePad, "ANALOG_R2");
            buttonL2 = GamePadConst(gamePad, "BUTTON_L2");
            buttonR3 = GamePadConst(gamePad, "BUTTON_R3");
            buttonR2 = GamePadConst(gamePad, "BUTTON_R2");
            buttonUp = GamePadConst(gamePad, "BUTTON_UP");
            buttonDown = GamePadConst(gamePad, "BUTTON_DOWN");
            buttonLeft = GamePadConst(gamePad, "BUTTON_LEFT");
            buttonRight = GamePadConst(gamePad, "BUTTON_RIGHT");

            step = "hooks";
            hookUpdateFrame = new Hook<Del_UpdateFrame>(UpdateFrame, mobile.GetMethod("UpdateFrame"));
            hookGetKey = new Hook<Del_GetKey>(GetKey, mobile.GetMethod("GetKey"));
            hookGetKeyDown = new Hook<Del_GetKey>(GetKeyDown, mobile.GetMethod("GetKeyDown"));
            hookGetAnalog = new Hook<Del_GetAnalog>(GetAnalog, mobile.GetMethod("GetAnalog"));

            debug = File.Exists(Path.Combine(Program.DataDir, "pad-debug.flag"));
            step = "nav";
            PadNav.Init(game, debug);
            PadGlyphs.Init(game, n => GamePadConst(gamePad, n), swap);
            initOk = true;
            Console.WriteLine("[ThorPad] controller support on (" + buttonKeys.Count + " buttons)");
        }

        static void Map(int type, params int[] keys)
        {
            if (type >= 0)
            {
                buttonKeys[type] = keys;
            }
        }

        static float AxisRaw(string name)
        {
            IL2Object r = mGetAxisRaw.Invoke(new IntPtr[] { new IL2String(name).ptr });
            return r == null ? float.NaN : *(float*)((byte*)r.ptr + 0x10);
        }

        static float DeadZone(float v)
        {
            return float.IsNaN(v) || Math.Abs(v) < StickDeadZone ? 0 : v;
        }

        static void PollAnalog()
        {
            // Unity legacy axes from the game's InputManager (joystick 1, Y positive = down):
            // Thor left stick = PCPad1_Axis_X/Y, right stick = PCPad1_Axis_3/4. Triggers come as L2/R2 buttons.
            analog[analogLX] = DeadZone(AxisRaw("PCPad1_Axis_X"));
            analog[analogLY] = -DeadZone(AxisRaw("PCPad1_Axis_Y"));
            analog[analogRX] = DeadZone(AxisRaw("PCPad1_Axis_3"));
            analog[analogRY] = -DeadZone(AxisRaw("PCPad1_Axis_4"));
            bool b;
            analog[analogL2] = held.TryGetValue(buttonL2, out b) && b ? 1 : 0;
            analog[analogR2] = held.TryGetValue(buttonR2, out b) && b ? 1 : 0;
        }

        /// <summary>The left stick also moves the focus cursor like the D-pad.</summary>
        static bool StickDirection(int type)
        {
            float v;
            if (type == buttonUp) return analog.TryGetValue(analogLY, out v) && v > StickAsDpad;
            if (type == buttonDown) return analog.TryGetValue(analogLY, out v) && v < -StickAsDpad;
            if (type == buttonRight) return analog.TryGetValue(analogLX, out v) && v > StickAsDpad;
            if (type == buttonLeft) return analog.TryGetValue(analogLX, out v) && v < -StickAsDpad;
            return false;
        }

        static void Poll()
        {
            foreach (KeyValuePair<int, int[]> kv in buttonKeys)
            {
                bool down = StickDirection(kv.Key);
                foreach (int key in kv.Value)
                {
                    down |= getKeyInt(key, IntPtr.Zero) != 0;
                }
                bool was;
                held.TryGetValue(kv.Key, out was);
                pressed[kv.Key] = down && !was;
                held[kv.Key] = down;
            }
        }

        static void UpdateFrame(IntPtr thisPtr, IntPtr method)
        {
            // State is polled once per frame from Tick (EventSystem.Update); the Input System path is unused.
        }

        // A direction PadNav moved the focus for is hidden from the game until it is released, so the game does
        // not move again from the new item (same frame or its own auto-repeat). Includes the left stick.
        static int maskedButton = -1;

        static bool GetKey(IntPtr thisPtr, int type, IntPtr method)
        {
            bool v;
            return type != maskedButton && held.TryGetValue(type, out v) && v;
        }

        static bool GetKeyDown(IntPtr thisPtr, int type, IntPtr method)
        {
            bool v;
            return type != maskedButton && pressed.TryGetValue(type, out v) && v;
        }

        static float GetAnalog(IntPtr thisPtr, int type, IntPtr method)
        {
            float v;
            if (maskedButton >= 0 && (type == analogLX || type == analogLY))
            {
                return 0;
            }
            return analog.TryGetValue(type, out v) ? v : 0;
        }

        // SelectionItem.TransitionMode up/down/right/left (debug log)
        const int TransitionModes = 0xE8;

        public static void Tick()
        {
            if (!initDone)
            {
                try { Init(); }
                catch (Exception e) { Console.WriteLine("[ThorPad] init failed at " + step + ": " + e); }
            }
            if (!initOk)
            {
                return;
            }
            byte use = 0;
            il2cpp_field_static_get_value(fUseGamePad, &use);
            if (use == 0)
            {
                // SelectorManager's static constructor (or a scene change) resets it
                use = 1;
                Import.Field.il2cpp_field_static_set_value(fUseGamePad, (IntPtr)(&use));
            }
            PollAnalog();
            Poll();
            IL2Object cur = mGetCurrentItem.Invoke();
            IntPtr item = cur == null ? IntPtr.Zero : cur.ptr;
            if (item != lastItem)
            {
                lastItem = item;
                if (item != IntPtr.Zero)
                {
                    if (debug)
                    {
                        int* modes = (int*)((byte*)item + TransitionModes);
                        Console.WriteLine("[ThorPad] focus " + PadNav.Describe(item) +
                            " up/down/right/left=" + modes[0] + "/" + modes[1] + "/" + modes[2] + "/" + modes[3]);
                    }
                }
            }
            dirDown[0] = Pressed(buttonUp); dirDown[1] = Pressed(buttonDown);
            dirDown[2] = Pressed(buttonRight); dirDown[3] = Pressed(buttonLeft);
            dirHeld[0] = Held(buttonUp); dirHeld[1] = Held(buttonDown);
            dirHeld[2] = Held(buttonRight); dirHeld[3] = Held(buttonLeft);
            if (maskedButton >= 0 && !Held(maskedButton))
            {
                maskedButton = -1;
            }
            int moved = PadNav.Tick(dirDown, dirHeld, item);
            if (moved >= 0)
            {
                maskedButton = moved == 0 ? buttonUp : moved == 1 ? buttonDown : moved == 2 ? buttonRight : buttonLeft;
            }
            if (debug && Pressed(buttonR3))
            {
                PadNav.Dump();
            }
        }

        static readonly bool[] dirDown = new bool[4], dirHeld = new bool[4];

        static bool Pressed(int type)
        {
            bool v;
            return pressed.TryGetValue(type, out v) && v;
        }

        static bool Held(int type)
        {
            bool v;
            return held.TryGetValue(type, out v) && v;
        }
    }
}
