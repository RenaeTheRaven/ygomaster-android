using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using IL2CPP;

namespace YgoMasterClient
{
    /// <summary>
    /// Feeds the card the player is looking at to the Thor's bottom-screen companion (thor-companion APK).
    ///
    /// Every card text panel (duel card info, deck editor, card lists, packs) asks YgomGame.Card.Content for
    /// the card's description, so the GetDesc* methods are hooked to note the card id. The full card info is
    /// looked up on the next frame tick and sent as one JSON line to 127.0.0.1:47290, where the companion
    /// listens. No companion running = nothing happens (the sender retries every few seconds).
    /// Data/companion-off.flag turns the feed off.
    /// </summary>
    static unsafe class CardFeed
    {
        public const int Port = 47290;

        delegate IntPtr Del_GetDesc(IntPtr thisPtr, int cardId, bool replaceAlnum, IntPtr method);
        static Hook<Del_GetDesc> hookGetDesc, hookGetDescNoPend, hookGetDescNoPendInfo;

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

        static readonly object sendLock = new object();
        static readonly Queue<string> pending = new Queue<string>();
        static string lastCard, lastArt;
        static readonly AutoResetEvent wake = new AutoResetEvent(false);

        static IL2Method M(IL2Class c, string name, int args)
        {
            return c.GetMethod(name, m => m.GetParameters().Length == args);
        }

        static void Init()
        {
            initDone = true;
            if (File.Exists(Path.Combine(Program.DataDir, "companion-off.flag")))
            {
                Console.WriteLine("[CardFeed] off (companion-off.flag)");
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

            Thread t = new Thread(SendLoop) { IsBackground = true, Name = "CardFeed" };
            t.Start();
            initOk = true;
            Console.WriteLine("[CardFeed] on, companion port " + Port);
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

        public static void Tick()
        {
            if (!initDone)
            {
                try { Init(); }
                catch (Exception e) { Console.WriteLine("[CardFeed] init failed: " + e); }
            }
            int id = seenCardId;
            if (!initOk)
            {
                return;
            }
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
                Send(Describe(id), true);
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

        static string Describe(int id)
        {
            IntPtr c = fInstance.GetValue().ptr;
            StringBuilder sb = new StringBuilder(512);
            sb.Append("{\"type\":\"card\",\"id\":").Append(id);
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
            sb.Append(",\"").Append(name).Append("\":\"");
            foreach (char ch in value ?? "")
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }

        static void Send(string line, bool isCard)
        {
            lock (sendLock)
            {
                if (isCard)
                {
                    lastCard = line;
                    lastArt = null;
                }
                else
                {
                    lastArt = line;
                }
                pending.Enqueue(line);
                while (pending.Count > 8)
                {
                    pending.Dequeue();
                }
            }
            wake.Set();
        }

        static void SendLoop()
        {
            while (true)
            {
                try
                {
                    using (TcpClient client = new TcpClient())
                    {
                        client.NoDelay = true;
                        client.Connect("127.0.0.1", Port);
                        NetworkStream stream = client.GetStream();
                        lock (sendLock)
                        {
                            // a fresh companion gets the current card straight away
                            pending.Clear();
                            if (lastCard != null) pending.Enqueue(lastCard);
                            if (lastArt != null) pending.Enqueue(lastArt);
                        }
                        Write(stream, "{\"type\":\"hello\",\"app\":\"YgoMaster\"}");
                        while (true)
                        {
                            string line;
                            lock (sendLock)
                            {
                                line = pending.Count > 0 ? pending.Dequeue() : null;
                            }
                            if (line != null)
                            {
                                Write(stream, line);
                            }
                            else if (!wake.WaitOne(5000))
                            {
                                Write(stream, "{\"type\":\"ping\"}");
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // companion not running (or it closed): retry quietly
                }
                Thread.Sleep(3000);
            }
        }

        static void Write(NetworkStream stream, string line)
        {
            byte[] b = Encoding.UTF8.GetBytes(line + "\n");
            stream.Write(b, 0, b.Length);
        }
    }
}
