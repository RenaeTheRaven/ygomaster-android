using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using IL2CPP;

namespace YgoMasterClient
{
    /// <summary>
    /// D-pad focus navigation for Master Duel's console UI on the mobile layouts.
    ///
    /// The mobile prefabs were never tuned for the pad: items block directions (TransitionMode None), point
    /// Manual links at items that only exist in the console layout, sit in another SelectorCluster than their
    /// neighbours (home: menu at priority 0, top bar at 2000) and the game's Automatic search jumps around
    /// on them (e.g. SHOP down -> SOLO). So for the focused item every direction the game does not handle
    /// itself (no input / transition-failed / selector callbacks, no working Manual link) is switched to None
    /// and moved here instead: the nearest selectable item in that direction, by on-screen position, across
    /// all activated clusters. Directions the game does handle are left alone, with a check two frames after
    /// the press that falls back to the same search if the focus did not move.
    /// Focus left on a destroyed or hidden item (e.g. from the previous screen) is left to the game, which
    /// picks a new one on the next press.
    /// </summary>
    static unsafe class PadNav
    {
        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)]
        static extern void il2cpp_field_static_get_value(IntPtr field, void* value);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate byte Del_IsActiveAndEnabled(IntPtr unitySelf, IntPtr method);
        static Del_IsActiveAndEnabled isActiveAndEnabled;

        // Direction order used here: 0 up, 1 down, 2 right, 3 left (SelectionItem field order).
        // View space (RectSelectionItem.viewPoints) is half-resolution pixels with y up.
        static readonly float[] dirX = { 0, 0, 1, -1 };
        static readonly float[] dirY = { 1, -1, 0, 0 };
        static readonly string[] dirName = { "up", "down", "right", "left" };

        // SelectionItem
        const int ItemSelector = 0x20, ItemInputCallbacks = 0xA0, ItemFailedCallbacks = 0xC0;
        const int ItemSelectable = 0xE1, ItemInteractable = 0xE2, ItemModes = 0xE8, ItemManualItems = 0xF8;
        // RectSelectionItem
        const int RectViewPoints = 0x160;
        // Selector
        const int SelectorItems = 0x20, SelectorPreSelectedItem = 0x28, SelectorInputModes = 0x58, SelectorInputCallbacks = 0x68;
        // SelectorCluster / SelectorGroup
        const int ClusterPriority = 0x10, ClusterGroups = 0x18, ClusterActivated = 0x40, GroupSelectors = 0x18;
        // SelectionItem.TransitionMode / Selector.InputMode
        const int ModeAutomatic = 0, ModeManual = 1, ModeNone = 2;
        const int SelectorInputModeCallback = 1;

        static IntPtr fClusters, rectItemClass;
        static IL2Method mSelectItem, mGetName;
        static bool ok;
        static bool debug;

        // Directions of the focused item that this class moves (switched to None)
        static IntPtr ownedItem;
        static readonly bool[] owned = new bool[4];

        // Check of a press the game handles: did the focus move?
        static int pendingDir = -1, pendingFrames;
        static IntPtr pendingItem;

        // Auto-repeat while a direction is held
        static int heldDir = -1;
        static long nextRepeat;
        const int RepeatStartMs = 380, RepeatMs = 130;

        public static void Init(IL2Assembly game, bool dbg)
        {
            debug = dbg;
            IL2Class sm = game.GetClass("SelectorManager", "YgomSystem.UI");
            fClusters = sm.GetField("clusters").ptr;
            mSelectItem = game.GetClass("SelectorCluster", "YgomSystem.UI").GetMethod("SelectItem", m => m.GetParameters().Length == 3);
            rectItemClass = game.GetClass("RectSelectionItem", "YgomSystem.UI").ptr;
            IL2Assembly core = Assembler.GetAssembly("UnityEngine.CoreModule");
            // Behaviour.isActiveAndEnabled is inlined in this build; call its native binding with m_CachedPtr
            IL2Method injected = core.GetClass("Behaviour", "UnityEngine").GetMethod("get_isActiveAndEnabled_Injected");
            if (injected != null)
            {
                isActiveAndEnabled = Marshal.GetDelegateForFunctionPointer<Del_IsActiveAndEnabled>(*(IntPtr*)injected.ptr);
            }
            mGetName = core.GetClass("Object", "UnityEngine").GetMethod("GetName");
            ok = fClusters != IntPtr.Zero && mSelectItem != null && rectItemClass != IntPtr.Zero && isActiveAndEnabled != null;
            Console.WriteLine(ok ? "[PadNav] on" : "[PadNav] off: missing game members");
        }

        static bool Alive(IntPtr obj)
        {
            // UnityEngine.Object.m_CachedPtr: zero once the native object is destroyed
            return obj != IntPtr.Zero && *(IntPtr*)((byte*)obj + 0x10) != IntPtr.Zero;
        }

        static bool ActiveAndEnabled(IntPtr behaviour)
        {
            return Alive(behaviour) && isActiveAndEnabled(*(IntPtr*)((byte*)behaviour + 0x10), IntPtr.Zero) != 0;
        }

        /// <summary>Debug: name and on-screen centre</summary>
        public static string Describe(IntPtr item)
        {
            float cx, cy, w, h;
            if (ok && Alive(item) && IsRectItem(item) && Bounds(item, out cx, out cy, out w, out h))
            {
                return Name(item) + "@" + cx.ToString("0") + "," + cy.ToString("0");
            }
            return Name(item);
        }

        public static string Name(IntPtr obj)
        {
            if (!Alive(obj))
            {
                return "(destroyed)";
            }
            try
            {
                IL2Object n = mGetName.Invoke(obj);
                return n == null ? "?" : new IL2String(n.ptr).ToString();
            }
            catch
            {
                return "?";
            }
        }

        /// <summary>Items of an il2cpp List&lt;T&gt; (_items at 0x10, _size at 0x18; array data at 0x20)</summary>
        static List<IntPtr> ListItems(IntPtr list)
        {
            List<IntPtr> res = new List<IntPtr>();
            if (list == IntPtr.Zero)
            {
                return res;
            }
            IntPtr arr = *(IntPtr*)((byte*)list + 0x10);
            int size = *(int*)((byte*)list + 0x18);
            if (arr == IntPtr.Zero)
            {
                return res;
            }
            long len = *(long*)((byte*)arr + 0x18);
            for (int i = 0; i < size && i < len; i++)
            {
                res.Add(*(IntPtr*)((byte*)arr + 0x20 + i * IntPtr.Size));
            }
            return res;
        }

        /// <summary>All clusters (SelectorManager.clusters: Dictionary&lt;int, SelectorCluster&gt;)</summary>
        static List<IntPtr> AllClusters()
        {
            List<IntPtr> res = new List<IntPtr>();
            IntPtr dict = IntPtr.Zero;
            il2cpp_field_static_get_value(fClusters, &dict);
            if (dict == IntPtr.Zero) return res;
            IntPtr entries = *(IntPtr*)((byte*)dict + 0x18);
            int count = *(int*)((byte*)dict + 0x20);
            if (entries == IntPtr.Zero) return res;
            long len = *(long*)((byte*)entries + 0x18);
            for (int i = 0; i < count && i < len; i++)
            {
                byte* e = (byte*)entries + 0x20 + i * 24;// int hashCode, int next, int key, (pad), SelectorCluster value
                IntPtr v = *(IntPtr*)(e + 16);
                if (*(int*)(e + 4) >= -1 && v != IntPtr.Zero) res.Add(v);
            }
            return res;
        }

        static bool IsRectItem(IntPtr item)
        {
            IntPtr klass = Import.Object.il2cpp_object_get_class(item);
            return klass == rectItemClass || Import.Class.il2cpp_class_is_subclass_of(klass, rectItemClass, false);
        }

        /// <summary>Centre and size of a RectSelectionItem in view space</summary>
        static bool Bounds(IntPtr item, out float cx, out float cy, out float w, out float h)
        {
            cx = cy = w = h = 0;
            IntPtr pts = *(IntPtr*)((byte*)item + RectViewPoints);
            if (pts == IntPtr.Zero)
            {
                return false;
            }
            long n = *(long*)((byte*)pts + 0x18);
            if (n < 1 || n > 16)
            {
                return false;
            }
            float* p = (float*)((byte*)pts + 0x20);
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                float x = p[i * 2], y = p[i * 2 + 1];
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y))
                {
                    return false;
                }
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
            cx = (minX + maxX) / 2; cy = (minY + maxY) / 2;
            w = maxX - minX; h = maxY - minY;
            return true;
        }

        static bool Usable(IntPtr item)
        {
            return Alive(item) && *((byte*)item + ItemSelectable) != 0 && *((byte*)item + ItemInteractable) != 0 &&
                IsRectItem(item) && ActiveAndEnabled(item);
        }

        /// <summary>The game reacts to this direction itself (callbacks), so leave it alone</summary>
        static bool GameHandles(IntPtr item, int dir)
        {
            if (*(IntPtr*)((byte*)item + ItemInputCallbacks + dir * 8) != IntPtr.Zero ||
                *(IntPtr*)((byte*)item + ItemFailedCallbacks + dir * 8) != IntPtr.Zero)
            {
                return true;
            }
            IntPtr selector = *(IntPtr*)((byte*)item + ItemSelector);
            if (Alive(selector))
            {
                if (*(int*)((byte*)selector + SelectorInputModes + dir * 4) == SelectorInputModeCallback ||
                    *(IntPtr*)((byte*)selector + SelectorInputCallbacks + dir * 8) != IntPtr.Zero)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Switch the focused item's directions the game would get wrong to None (moved here)</summary>
        static void TakeOver(IntPtr item)
        {
            if (item != ownedItem)
            {
                ownedItem = item;
                for (int i = 0; i < 4; i++) owned[i] = false;
            }
            float cx, cy, w, h;
            if (!Alive(item) || !IsRectItem(item) || !Bounds(item, out cx, out cy, out w, out h))
            {
                return;
            }
            int* modes = (int*)((byte*)item + ItemModes);
            for (int i = 0; i < 4; i++)
            {
                if (owned[i] || GameHandles(item, i))
                {
                    continue;
                }
                int mode = modes[i];
                bool take = mode == ModeAutomatic || mode == ModeNone;
                if (mode == ModeManual)
                {
                    IntPtr target = *(IntPtr*)((byte*)item + ItemManualItems + i * 8);
                    take = !Usable(target);
                }
                if (take)
                {
                    modes[i] = ModeNone;
                    owned[i] = true;
                }
            }
        }

        /// <summary>
        /// Called every frame after the pad was polled. dirDown/dirHeld: up, down, right, left.
        /// Returns the direction moved here (hide it from the game until released), else -1.
        /// </summary>
        public static int Tick(bool[] dirDown, bool[] dirHeld, IntPtr currentItem)
        {
            if (!ok)
            {
                return -1;
            }
            if (currentItem != IntPtr.Zero && ActiveAndEnabled(currentItem))
            {
                TakeOver(currentItem);
            }
            if (pendingDir >= 0 && --pendingFrames <= 0)
            {
                int dir = pendingDir;
                pendingDir = -1;
                if (currentItem == pendingItem && currentItem != IntPtr.Zero && ActiveAndEnabled(currentItem) &&
                    !GameHandles(currentItem, dir))
                {
                    Move(dir, currentItem, "fallback");
                }
            }


            int pressDir = -1;
            for (int i = 0; i < 4; i++)
            {
                if (dirDown[i]) { pressDir = i; break; }
            }
            long now = Environment.TickCount64;
            if (pressDir >= 0)
            {
                heldDir = pressDir;
                nextRepeat = now + RepeatStartMs;
            }
            else if (heldDir >= 0 && dirHeld[heldDir])
            {
                if (now >= nextRepeat)
                {
                    pressDir = heldDir;
                    nextRepeat = now + RepeatMs;
                }
            }
            else
            {
                heldDir = -1;
            }
            if (pressDir < 0 || currentItem == IntPtr.Zero || !ActiveAndEnabled(currentItem))
            {
                return -1;// no focus / stale focus: the game picks a new item itself
            }
            if (currentItem == ownedItem && owned[pressDir])
            {
                // Only hide the press from the game when the focus moved: with no target it still reaches the
                // item's own key callbacks (sliders, toggles).
                return Move(pressDir, currentItem, "own") ? pressDir : -1;
            }
            if (pendingDir < 0)
            {
                pendingDir = pressDir;
                pendingItem = currentItem;
                pendingFrames = 2;
            }
            return -1;
        }

        static bool Move(int dir, IntPtr item, string why)
        {
            IntPtr best = IntPtr.Zero;
            try
            {
                IntPtr cluster;
                best = Find(dir, item, out cluster);
                if (best != IntPtr.Zero)
                {
                    byte f = 0;
                    mSelectItem.Invoke(cluster, new IntPtr[] { best, (IntPtr)(&f), (IntPtr)(&f) });
                }
                if (debug)
                {
                    Console.WriteLine("[PadNav] " + why + " " + dirName[dir] + " " + Describe(item) + " -> " +
                        (best == IntPtr.Zero ? "none" : Describe(best)));
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("[PadNav] " + e.Message);
            }
            return best != IntPtr.Zero;
        }

        /// <summary>Nearest selectable item in that direction, across all activated clusters</summary>
        static IntPtr Find(int dir, IntPtr item, out IntPtr bestCluster)
        {
            bestCluster = IntPtr.Zero;
            float cx, cy, w, h;
            if (!IsRectItem(item) || !Bounds(item, out cx, out cy, out w, out h))
            {
                return IntPtr.Zero;
            }
            float dx = dirX[dir], dy = dirY[dir];
            IntPtr best = IntPtr.Zero, bestSelector = IntPtr.Zero;
            float bestScore = float.MaxValue;
            foreach (IntPtr c in AllClusters())
            {
                if (*((byte*)c + ClusterActivated) == 0) continue;
                foreach (IntPtr group in ListItems(*(IntPtr*)((byte*)c + ClusterGroups)))
                {
                    if (group == IntPtr.Zero) continue;
                    foreach (IntPtr selector in ListItems(*(IntPtr*)((byte*)group + GroupSelectors)))
                    {
                        if (!ActiveAndEnabled(selector)) continue;
                        foreach (IntPtr other in ListItems(*(IntPtr*)((byte*)selector + SelectorItems)))
                        {
                            if (other == item || other == IntPtr.Zero || !Usable(other)) continue;
                            float ox, oy, ow, oh;
                            if (!Bounds(other, out ox, out oy, out ow, out oh) || ow < 1 || oh < 1) continue;
                            // The other item must lie beyond this one's edge in that direction (a little overlap
                            // allowed); prefer close and well-aligned items.
                            float along = (ox - cx) * dx + (oy - cy) * dy;
                            float halfSelf = Math.Abs(dx) * w / 2 + Math.Abs(dy) * h / 2;
                            float halfOther = Math.Abs(dx) * ow / 2 + Math.Abs(dy) * oh / 2;
                            float gap = along - halfSelf - halfOther;
                            if (along <= 0 || gap < -Math.Min(halfSelf, halfOther))
                            {
                                continue;
                            }
                            float perp = Math.Abs((ox - cx) * dy - (oy - cy) * dx);
                            float perpHalf = Math.Abs(dy) * (w + ow) / 2 + Math.Abs(dx) * (h + oh) / 2;
                            float misalign = Math.Max(0, perp - perpHalf);// 0 when the items overlap sideways
                            float score = Math.Max(gap, 0) + misalign * 3 + perp * 0.25f;
                            if (score < bestScore)
                            {
                                bestScore = score;
                                best = other;
                                bestCluster = c;
                                bestSelector = selector;
                            }
                        }
                    }
                }
            }
            // Entering another list: go back to the item it last had focused (e.g. the active settings category
            // rather than whichever category happens to be level with the item), if that is also this way.
            IntPtr itemSelector = *(IntPtr*)((byte*)item + ItemSelector);
            if (best != IntPtr.Zero && bestSelector != itemSelector)
            {
                IntPtr pre = *(IntPtr*)((byte*)bestSelector + SelectorPreSelectedItem);
                float px, py, pw, ph;
                if (pre != IntPtr.Zero && pre != best && pre != item && Usable(pre) && Bounds(pre, out px, out py, out pw, out ph) &&
                    (px - cx) * dx + (py - cy) * dy > 0 && ListItems(*(IntPtr*)((byte*)bestSelector + SelectorItems)).Contains(pre))
                {
                    best = pre;
                }
            }
            return best;
        }

        /// <summary>Debug (pad-debug.flag + Select+L1): every activated cluster's selectors and items</summary>
        public static void Dump()
        {
            if (!ok) return;
            foreach (IntPtr c in AllClusters())
            {
                Console.WriteLine("[PadNav] cluster prio " + *(int*)((byte*)c + ClusterPriority) + " activated=" + *((byte*)c + ClusterActivated));
                if (*((byte*)c + ClusterActivated) == 0) continue;
                foreach (IntPtr group in ListItems(*(IntPtr*)((byte*)c + ClusterGroups)))
                {
                    if (group == IntPtr.Zero) continue;
                    foreach (IntPtr selector in ListItems(*(IntPtr*)((byte*)group + GroupSelectors)))
                    {
                        Console.WriteLine("[PadNav]  selector " + Name(selector) + " active=" + ActiveAndEnabled(selector));
                        foreach (IntPtr other in ListItems(*(IntPtr*)((byte*)selector + SelectorItems)))
                        {
                            if (other == IntPtr.Zero) continue;
                            float ox = 0, oy = 0, ow = 0, oh = 0;
                            bool b = Alive(other) && IsRectItem(other) && Bounds(other, out ox, out oy, out ow, out oh);
                            int* m = (int*)((byte*)other + ItemModes);
                            Console.WriteLine("[PadNav]   " + Name(other) + " usable=" + Usable(other) + " modes=" + m[0] + m[1] + m[2] + m[3] +
                                (b ? " at " + ox.ToString("0") + "," + oy.ToString("0") + " " + ow.ToString("0") + "x" + oh.ToString("0") : ""));
                        }
                    }
                }
            }
        }
    }
}
