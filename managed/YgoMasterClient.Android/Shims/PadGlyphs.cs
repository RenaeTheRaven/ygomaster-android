using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using IL2CPP;

namespace YgoMasterClient
{
    /// <summary>
    /// Button prompt badges that match the AYN Thor's face buttons. The game's Android build draws PlayStation
    /// symbols (✕ ○ △ □); the Thor is labelled Nintendo-style: A right (red), B bottom (yellow), X top (blue),
    /// Y left (green). GamePadIconUtil.GetButtonIconSprite(button_id, variation) is hooked to hand out our own
    /// badges (YgoMaster/PadGlyphs/{A,B,X,Y}.png, drawn by tools/make-pad-glyphs.py), scaled to the size of the
    /// sprite they replace. Decide/Cancel prompts resolve to the button actually configured (pad-swap-ab.flag).
    /// Shoulder, stick and Start/Select badges are left as they are.
    ///
    /// On by default only when ro.product.model contains "Thor" (other controllers keep the game's glyphs).
    /// Data/pad-glyphs-thor.flag forces them on, Data/pad-glyphs-off.flag off.
    /// </summary>
    static unsafe class PadGlyphs
    {
        [DllImport("libc", EntryPoint = "__system_property_get")]
        static extern int SystemPropertyGet(string name, byte[] value);

        delegate IntPtr Del_GetButtonIconSprite(int buttonId, int variation, IntPtr method);
        static Hook<Del_GetButtonIconSprite> hookGetButtonIconSprite;

        static string dir;
        static readonly Dictionary<int, string> letters = new Dictionary<int, string>(); // game button id -> badge
        static readonly Dictionary<string, IntPtr> sprites = new Dictionary<string, IntPtr>(); // letter/variation -> Sprite
        // Sprite.rect / pixelsPerUnit are inlined in this build: call the native _Injected bindings directly
        delegate void Del_GetRect(IntPtr self, AssetHelper.Rect* ret, IntPtr method);
        delegate float Del_GetPpu(IntPtr self, IntPtr method);
        static Del_GetRect getRect;
        static Del_GetPpu getPpu;
        delegate void Del_SetHideFlags(IntPtr self, int flags, IntPtr method);
        static Del_SetHideFlags setHideFlags;
        static bool loggedFirst;
        static string step;

        static string Prop(string name)
        {
            try
            {
                byte[] buf = new byte[96];
                int n = SystemPropertyGet(name, buf);
                return n > 0 ? Encoding.UTF8.GetString(buf, 0, n) : "";
            }
            catch
            {
                return "";
            }
        }

        public static void Init(IL2Assembly game, Func<string, int> gamePadConst, bool swapAB)
        {
            try
            {
                string data = Program.DataDir;
                string model = Prop("ro.product.model");
                bool on = File.Exists(Path.Combine(data, "pad-glyphs-thor.flag"))
                    || (model.IndexOf("Thor", StringComparison.OrdinalIgnoreCase) >= 0 && !File.Exists(Path.Combine(data, "pad-glyphs-off.flag")));
                if (!on)
                {
                    Console.WriteLine("[PadGlyphs] off (model \"" + model + "\"): game's own glyphs");
                    return;
                }
                dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(data)), "PadGlyphs");
                if (!File.Exists(Path.Combine(dir, "A.png")))
                {
                    Console.WriteLine("[PadGlyphs] off (no " + dir + ")");
                    return;
                }
                int down = gamePadConst("BUTTON_RDOWN"), right = gamePadConst("BUTTON_RRIGHT");
                letters[down] = "B";
                letters[right] = "A";
                letters[gamePadConst("BUTTON_RUP")] = "X";
                letters[gamePadConst("BUTTON_RLEFT")] = "Y";
                // functional buttons: whichever physical button ThorPad maps them to
                letters[gamePadConst("BUTTON_FUNC_DECISION")] = swapAB ? "A" : "B";
                letters[gamePadConst("BUTTON_FUNC_CANCEL")] = swapAB ? "B" : "A";

                IL2Assembly core = Assembler.GetAssembly("UnityEngine.CoreModule");
                IL2Class spriteClass = core.GetClass("Sprite", "UnityEngine");
                getRect = Marshal.GetDelegateForFunctionPointer<Del_GetRect>(*(IntPtr*)spriteClass.GetMethod("get_rect_Injected").ptr);
                getPpu = Marshal.GetDelegateForFunctionPointer<Del_GetPpu>(*(IntPtr*)spriteClass.GetMethod("get_pixelsPerUnit_Injected").ptr);
                setHideFlags = Marshal.GetDelegateForFunctionPointer<Del_SetHideFlags>(
                    *(IntPtr*)core.GetClass("Object", "UnityEngine").GetMethod("set_hideFlags_Injected").ptr);

                IL2Class util = game.GetClass("GamePadIconUtil", "YgomSystem.Utility");
                hookGetButtonIconSprite = new Hook<Del_GetButtonIconSprite>(GetButtonIconSprite,
                    util.GetMethod("GetButtonIconSprite", m => m.GetParameters().Length == 2));
                Console.WriteLine("[PadGlyphs] Thor badges on (model \"" + model + "\", " + (swapAB ? "A" : "B") + " = accept)");
            }
            catch (Exception e)
            {
                Console.WriteLine("[PadGlyphs] init: " + e);
            }
        }

        static IntPtr GetButtonIconSprite(int buttonId, int variation, IntPtr method)
        {
            IntPtr original = hookGetButtonIconSprite.Original(buttonId, variation, method);
            string letter;
            if (original == IntPtr.Zero || !letters.TryGetValue(buttonId, out letter))
            {
                return original;
            }
            try
            {
                IntPtr ours = Badge(letter, variation, original);
                return ours != IntPtr.Zero ? ours : original;
            }
            catch (Exception e)
            {
                Console.WriteLine("[PadGlyphs] " + letter + " (" + step + "): " + e);
                return original;
            }
        }

        static bool Alive(IntPtr unityObject)
        {
            return unityObject != IntPtr.Zero && *(IntPtr*)((byte*)unityObject + 0x10) != IntPtr.Zero;
        }

        static void KeepLoaded(IntPtr unityObject)
        {
            // HideFlags.DontUnloadUnusedAsset: survives the UnloadUnusedAssets of scene changes
            setHideFlags(*(IntPtr*)((byte*)unityObject + 0x10), 32, IntPtr.Zero);
        }

        /// <summary>Our badge as a Sprite the same on-screen size as the game's glyph it replaces.</summary>
        static IntPtr Badge(string letter, int variation, IntPtr original)
        {
            string key = letter + variation;
            IntPtr sprite;
            if (sprites.TryGetValue(key, out sprite) && Alive(sprite))
            {
                return sprite;
            }
            step = "rect";
            IntPtr native = *(IntPtr*)((byte*)original + 0x10); // m_CachedPtr
            AssetHelper.Rect r;
            getRect(native, &r, IntPtr.Zero);
            int ow = (int)r.m_Width, oh = (int)r.m_Height;
            step = "ppu";
            float ppu = getPpu(native, IntPtr.Zero);
            step = "texture";
            IntPtr tex = AssetHelper.TextureFromPNG(Path.Combine(dir, letter + ".png"), "ThorPad_" + letter, false);
            if (tex == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            int tw, th;
            AssetHelper.GetTextureSize(tex, out tw, out th);
            // same world size as the original: scale pixels-per-unit by our size / theirs
            float ourPpu = ow > 0 ? ppu * tw / ow : ppu;
            step = "sprite";
            sprite = AssetHelper.SpriteFromTexture(tex, "ThorPad_" + key, default(AssetHelper.Rect), ourPpu);
            if (sprite == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            step = "keep";
            KeepLoaded(tex);
            KeepLoaded(sprite);
            sprites[key] = sprite;
            if (!loggedFirst)
            {
                loggedFirst = true;
                Console.WriteLine("[PadGlyphs] replacing " + ow + "x" + oh + "@" + ppu + " glyphs with " + tw + "x" + th + "@" + ourPpu);
            }
            return sprite;
        }
    }
}
