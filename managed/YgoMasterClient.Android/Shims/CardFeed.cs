using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using IL2CPP;

namespace YgoMasterClient
{
    /// <summary>
    /// Feeds the card the player is looking at to the Thor's bottom-screen companion (see Companion).
    ///
    /// Every card text panel (duel card info, deck editor, card lists, packs) asks YgomGame.Card.Content for
    /// the card's description, so the GetDesc* methods are hooked to note the card id. The full card info is
    /// looked up on the next frame tick and posted as one JSON line. Cards tapped in the companion (duel log,
    /// graveyards, recent list) come back as requests and are described the same way.
    /// </summary>
    static unsafe class CardFeed
    {
        delegate IntPtr Del_GetDesc(IntPtr thisPtr, int cardId, bool replaceAlnum, IntPtr method);
        delegate void Del_ShowCardInfo(IntPtr thisPtr, int position, IntPtr method);
        static Hook<Del_GetDesc> hookGetDesc, hookGetDescNoPend, hookGetDescNoPendInfo;
        static Hook<Del_ShowCardInfo> hookShowCardInfo;

        static bool initDone, initOk;
        static IL2Field fInstance;
        static IL2Method mGetName, mGetDescNoPend, mGetDescOfPend, mGetAttr, mGetAttrText, mGetType, mGetTypeText,
            mGetKind, mGetKindText, mGetIcon, mGetIconText, mGetFrame, mGetLevel, mGetRank, mGetLink, mGetLinkMask,
            mGetAtk, mGetDef, mGetScaleL;

        static volatile int seenCardId;
        static int sentCardId;
        static bool inLookup;

        // Card art: loaded once the card has stayed in view for a few frames (loading is synchronous)
        const int ArtDelayFrames = 15;
        const int ArtCacheSize = 48;
        static int stableFrames, artSentId;
        static readonly Dictionary<int, string> artCache = new Dictionary<int, string>();
        static readonly Queue<int> artOrder = new Queue<int>();

        static int requestedId;

        static IL2Method M(IL2Class c, string name, int args)
        {
            return c.GetMethod(name, m => m.GetParameters().Length == args);
        }

        static void Init()
        {
            initDone = true;
            if (!Companion.Init())
            {
                return;
            }
            IL2Class content = Assembler.GetAssembly("Assembly-CSharp").GetClass("Content", "YgomGame.Card");
            fInstance = content.GetField("s_instance");
            mGetName = M(content, "GetName", 2);
            mGetDescNoPend = M(content, "GetDescWithoutPendulumForCardInfo", 2);
            mGetDescOfPend = M(content, "GetDescOfPendulumForCardInfo", 2);
            mGetAttr = M(content, "GetAttr", 1);
            mGetAttrText = M(content, "GetAttributeText", 1);
            mGetType = M(content, "GetType", 1);
            mGetTypeText = M(content, "GetTypeText", 1);
            mGetKind = M(content, "GetKind", 1);
            mGetKindText = M(content, "GetKindText", 1);
            mGetIcon = M(content, "GetIcon", 1);
            mGetIconText = M(content, "GetIconText", 1);
            mGetFrame = M(content, "GetFrame", 1);
            mGetLevel = M(content, "GetLevel", 1);
            mGetRank = M(content, "GetRank", 1);
            mGetLink = M(content, "GetLinkNum", 1);
            mGetLinkMask = M(content, "GetLinkMask", 1);
            mGetAtk = M(content, "GetAtk", 1);
            mGetDef = M(content, "GetDef", 1);
            mGetScaleL = M(content, "GetScaleL", 1);

            hookGetDesc = new Hook<Del_GetDesc>(GetDesc, M(content, "GetDesc", 2));
            hookGetDescNoPend = new Hook<Del_GetDesc>(GetDescNoPend, M(content, "GetDescWithoutPendulum", 2));
            hookGetDescNoPendInfo = new Hook<Del_GetDesc>(GetDescNoPendInfo, mGetDescNoPend);
            initOk = true;
            IL2Class duelCardInfo = Assembler.GetAssembly("Assembly-CSharp").GetClass("CardInfo", "YgomGame.Duel");
            hookShowCardInfo = new Hook<Del_ShowCardInfo>(ShowCardInfo, M(duelCardInfo, "Show", 1));
            Console.WriteLine("[CardFeed] on");
        }

        static void Note(int cardId)
        {
            if (!inLookup && cardId > 0)
            {
                seenCardId = cardId;
            }
        }

        static IntPtr GetDesc(IntPtr thisPtr, int cardId, bool replaceAlnum, IntPtr method)
        {
            Note(cardId);
            return hookGetDesc.Original(thisPtr, cardId, replaceAlnum, method);
        }

        static IntPtr GetDescNoPend(IntPtr thisPtr, int cardId, bool replaceAlnum, IntPtr method)
        {
            Note(cardId);
            return hookGetDescNoPend.Original(thisPtr, cardId, replaceAlnum, method);
        }

        static IntPtr GetDescNoPendInfo(IntPtr thisPtr, int cardId, bool replaceAlnum, IntPtr method)
        {
            Note(cardId);
            return hookGetDescNoPendInfo.Original(thisPtr, cardId, replaceAlnum, method);
        }

        static void ShowCardInfo(IntPtr thisPtr, int position, IntPtr method)
        {
            // Populate the card first so its description lookup still feeds the companion.
            hookShowCardInfo.Original(thisPtr, position, method);
            if (!Companion.Active || !DuelFeed.Active) return;
            IntPtr panel = UnityEngine.Component.GetGameObject(thisPtr);
            if (panel != IntPtr.Zero) UnityEngine.GameObject.SetActive(panel, false);
        }

        public static void Tick()
        {
            if (!initDone)
            {
                try { Init(); }
                catch (Exception e) { Console.WriteLine("[CardFeed] init failed: " + e); }
            }
            if (!initOk || !Companion.Update())
            {
                return; // no second screen: nothing to show, so no lookups
            }
            int req = Companion.TakeRequest();
            if (req > 0)
            {
                // a card tapped in the companion: show it as if the player had looked at it
                requestedId = req;
                seenCardId = req;
                sentCardId = 0;
            }
            int id = seenCardId;
            if (id == sentCardId)
            {
                if (id != artSentId && ++stableFrames >= ArtDelayFrames)
                {
                    artSentId = id;
                    inLookup = true;
                    try
                    {
                        string art = Art(id);
                        if (art != null)
                        {
                            Send("{\"type\":\"art\",\"id\":" + id + ",\"jpg\":\"" + art + "\"}", false);
                        }
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine("[CardFeed] art " + id + ": " + e.Message);
                    }
                    finally
                    {
                        inLookup = false;
                    }
                }
                return;
            }
            sentCardId = id;
            stableFrames = 0;
            inLookup = true;
            try
            {
                Send(Describe(id, id == requestedId), true);
                requestedId = 0;
            }
            catch (Exception e)
            {
                Console.WriteLine("[CardFeed] lookup " + id + ": " + e.Message);
            }
            finally
            {
                inLookup = false;
            }
        }

        /// <summary>The card's artwork as base64 JPEG, or null.</summary>
        static string Art(int id)
        {
            string cached;
            if (artCache.TryGetValue(id, out cached))
            {
                return cached;
            }
            string path = null;
            foreach (string region in new[] { "tcg", "ocg" })
            {
                string p = "Card/Images/Illust/" + region + "/" + id;
                if (AssetHelper.FileExists(p))
                {
                    path = p;
                    break;
                }
            }
            if (path == null)
            {
                return null;
            }
            IntPtr tex = AssetHelper.GetLoadedAsset(path);
            bool loadedHere = tex == IntPtr.Zero;
            if (loadedHere)
            {
                tex = AssetHelper.LoadImmediateAsset(path);
            }
            string result = null;
            try
            {
                if (tex != IntPtr.Zero)
                {
                    byte[] jpg = AssetHelper.TextureToJPG(tex);
                    if (jpg != null)
                    {
                        result = Convert.ToBase64String(jpg);
                    }
                }
            }
            finally
            {
                if (loadedHere && tex != IntPtr.Zero)
                {
                    AssetHelper.Unload(path);
                }
            }
            if (result != null)
            {
                artCache[id] = result;
                artOrder.Enqueue(id);
                while (artOrder.Count > ArtCacheSize)
                {
                    artCache.Remove(artOrder.Dequeue());
                }
            }
            return result;
        }

        static int Int(IntPtr instance, IL2Method m, int arg)
        {
            IL2Object r = m.Invoke(instance, new IntPtr[] { (IntPtr)(&arg) });
            return r == null ? 0 : *(int*)((byte*)r.ptr + 0x10);
        }

        static string Str(IntPtr instance, IL2Method m, int arg)
        {
            IL2Object r = m.Invoke(instance, new IntPtr[] { (IntPtr)(&arg) });
            return r == null ? "" : new IL2String(r.ptr).ToString();
        }

        static string Str2(IntPtr instance, IL2Method m, int cardId)
        {
            byte replaceAlnum = 0;
            IL2Object r = m.Invoke(instance, new IntPtr[] { (IntPtr)(&cardId), (IntPtr)(&replaceAlnum) });
            return r == null ? "" : new IL2String(r.ptr).ToString();
        }

        /// <summary>The card's name (for the duel log), cached.</summary>
        public static string Name(int id)
        {
            string n;
            if (names.TryGetValue(id, out n))
            {
                return n;
            }
            if (!initOk || id <= 0)
            {
                return "#" + id;
            }
            inLookup = true;
            try
            {
                n = Str2(fInstance.GetValue().ptr, mGetName, id);
            }
            catch
            {
                n = "#" + id;
            }
            finally
            {
                inLookup = false;
            }
            names[id] = n;
            return n;
        }
        static readonly Dictionary<int, string> names = new Dictionary<int, string>();

        static string Describe(int id, bool requested)
        {
            IntPtr c = fInstance.GetValue().ptr;
            StringBuilder sb = new StringBuilder(512);
            sb.Append("{\"type\":\"card\",\"id\":").Append(id);
            if (requested) sb.Append(",\"requested\":true");
            Field(sb, "name", Str2(c, mGetName, id));
            Field(sb, "desc", Str2(c, mGetDescNoPend, id));
            Field(sb, "pendDesc", Str2(c, mGetDescOfPend, id));
            int frame = Int(c, mGetFrame, id);
            sb.Append(",\"frame\":").Append(frame);
            int attr = Int(c, mGetAttr, id);
            sb.Append(",\"attr\":").Append(attr);
            Field(sb, "attrText", Str(c, mGetAttrText, attr));
            int icon = Int(c, mGetIcon, id);
            Field(sb, "iconText", icon == 0 ? "" : Str(c, mGetIconText, icon));
            bool spellTrap = frame == 7 || frame == 8;
            if (!spellTrap)
            {
                Field(sb, "typeText", Str(c, mGetTypeText, Int(c, mGetType, id)));
                Field(sb, "kindText", Str(c, mGetKindText, Int(c, mGetKind, id)));
                sb.Append(",\"level\":").Append(Int(c, mGetLevel, id));
                sb.Append(",\"rank\":").Append(Int(c, mGetRank, id));
                sb.Append(",\"link\":").Append(Int(c, mGetLink, id));
                sb.Append(",\"linkMask\":").Append(Int(c, mGetLinkMask, id));
                sb.Append(",\"atk\":").Append(Int(c, mGetAtk, id));
                sb.Append(",\"def\":").Append(Int(c, mGetDef, id));
                sb.Append(",\"scale\":").Append(Int(c, mGetScaleL, id));
            }
            return sb.Append('}').ToString();
        }

        static void Field(StringBuilder sb, string name, string value)
        {
            Companion.Field(sb, name, value);
        }

        static void Send(string line, bool isCard)
        {
            if (isCard)
            {
                Companion.Forget("art");
            }
            Companion.Post(line, isCard ? "card" : "art");
        }
    }
}
