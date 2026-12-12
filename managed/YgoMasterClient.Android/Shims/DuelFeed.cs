using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using IL2CPP;
using YgoMaster;

namespace YgoMasterClient
{
    /// <summary>
    /// Duel dashboard for the companion: life points, turn/phase, pile sizes, graveyards/banished/Extra Deck,
    /// and a running duel log.
    ///
    /// The duel engine (libduel.so) is asked for the location of every card each time it reports an effect
    /// (DuelDll.RunEffect -> OnRunEffect), and the log is written from what changed: cards moving between
    /// zones, flips, LP changes, turns. Only what the player could see is named: the opponent's hand, sets and
    /// deck stay anonymous unless they are revealed.
    /// Data/duelfeed-debug.flag logs the raw engine events and snapshots to logcat.
    /// </summary>
    static class DuelFeed
    {
        const string Duel = "duel";
        [DllImport(Duel)] static extern int DLL_DuelGetLP(int player);
        [DllImport(Duel)] static extern int DLL_DuelWhichTurnNow();
        [DllImport(Duel)] static extern uint DLL_DuelGetCurrentPhase();
        [DllImport(Duel)] static extern uint DLL_DuelGetTurnNum();
        [DllImport(Duel)] static extern int DLL_DuelIsMyself(int player);
        [DllImport(Duel)] static extern int DLL_DuelGetCardNum(int player, int locate);
        [DllImport(Duel)] static extern int DLL_DuelGetCardUniqueID(int player, int position, int index);
        [DllImport(Duel)] static extern uint DLL_DuelGetCardIDByUniqueID2(int uniqueId);
        [DllImport(Duel)] static extern int DLL_DuelGetCardFace(int player, int position, int index);
        [DllImport(Duel)] static extern bool DLL_DuelGetHandCardOpen(int player, int index);
        [DllImport(Duel)] static extern int DLL_DuelGetDuelResult();

        // engine locations
        public const int MonsterFirst = 0, MonsterLast = 6;   // 5 Main Monster Zones + 2 Extra Monster Zones
        public const int SpellFirst = 7, SpellLast = 11, FieldZone = 12;
        public const int Hand = 13, Extra = 14, Deck = 15, Grave = 16, Banish = 17, PosCount = 18;

        struct Loc
        {
            public int player, pos, index, cardId;
            public bool faceUp;
        }

        static bool initDone, initOk, debug;
        static IL2Field fDuelClientInstance;
        static volatile bool dirty;
        static volatile bool sawStart;
        // while the CPU "thinks" it plays moves out on the engine and the queries return that simulated state
        static volatile bool cpuThinking;
        static bool active;
        internal static bool Active => active;
        static int me;
        static Dictionary<int, Loc> prev = new Dictionary<int, Loc>();
        static int[] prevLp = new int[2];
        static int prevTurn, prevTurnPlayer;
        static uint prevPhase;
        static string lastState;
        static int frames, logSeq;
        static readonly object evLock = new object();
        static readonly List<int[]> events = new List<int[]>();

        static void Init()
        {
            initDone = true;
            if (!Companion.Init())
            {
                return;
            }
            debug = File.Exists(Path.Combine(Program.DataDir, "duelfeed-debug.flag"));
            IL2Class dc = Assembler.GetAssembly("Assembly-CSharp").GetClass("DuelClient", "YgomGame.Duel");
            fDuelClientInstance = dc.GetField("instance");
            initOk = fDuelClientInstance != null;
            Console.WriteLine("[DuelFeed] " + (initOk ? "on" : "off (no DuelClient.instance)") + (debug ? " (debug)" : ""));
        }

        /// <summary>Called by the engine (via DuelDll.RunEffect) for every visual effect it asks the client to play.</summary>
        public static void OnRunEffect(int id, int param1, int param2, int param3)
        {
            if (id == (int)DuelViewType.DuelStart)
            {
                sawStart = true;
                cpuThinking = false;
            }
            else if (id == (int)DuelViewType.CpuThinking)
            {
                cpuThinking = param2 == 0;
            }
            if (cpuThinking && id != (int)DuelViewType.DuelEnd)
            {
                return; // simulated by the CPU, not happening
            }
            if (!Companion.Active)
            {
                return;
            }
            dirty = true;
            if (debug || id == (int)DuelViewType.BattleAttack || id == (int)DuelViewType.ChainSet
                || id == (int)DuelViewType.CutinActivate || id == (int)DuelViewType.DuelEnd)
            {
                lock (evLock)
                {
                    if (events.Count < 256)
                    {
                        events.Add(new[] { id, param1, param2, param3 });
                    }
                }
            }
        }

        public static void Tick()
        {
            if (!initDone)
            {
                try { Init(); }
                catch (Exception e) { Console.WriteLine("[DuelFeed] init failed: " + e); }
            }
            if (!initOk)
            {
                return;
            }
            if (!Companion.Active)
            {
                // no second screen (single-screen device, or it went away): don't touch the engine.
                // If a screen appears mid-duel, Begin() takes a fresh snapshot.
                active = false;
                return;
            }
            try
            {
                bool inDuel = DuelClientAlive();
                if (!inDuel)
                {
                    if (active || sawStart)
                    {
                        active = false;
                        sawStart = false;
                        Companion.Post("{\"type\":\"duel\",\"active\":false}", Duel);
                        Companion.Forget(Duel);
                    }
                    return;
                }
                if (!sawStart)
                {
                    return;
                }
                if (!active)
                {
                    Begin();
                }
                frames++;
                if (!cpuThinking && (dirty || frames % 30 == 0))
                {
                    dirty = false;
                    Poll();
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("[DuelFeed] " + e);
                initOk = false;
            }
        }

        static bool DuelClientAlive()
        {
            IL2Object o = fDuelClientInstance.GetValue();
            return o != null && o.ptr != IntPtr.Zero;
        }

        static void Begin()
        {
            active = true;
            lock (evLock)
            {
                events.Clear();
            }
            me = DLL_DuelIsMyself(0) != 0 ? 0 : 1;
            prev = Snapshot();
            for (int p = 0; p < 2; p++) prevLp[p] = DLL_DuelGetLP(p);
            prevTurn = (int)DLL_DuelGetTurnNum();
            prevTurnPlayer = DLL_DuelWhichTurnNow();
            prevPhase = DLL_DuelGetCurrentPhase();
            lastState = null;
            logSeq = 0;
            Companion.Post("{\"type\":\"duelStart\"}");
            if (debug) DumpSnapshot("start", prev);
        }

        static Dictionary<int, Loc> Snapshot()
        {
            Dictionary<int, Loc> d = new Dictionary<int, Loc>(128);
            for (int p = 0; p < 2; p++)
            {
                for (int pos = 0; pos < PosCount; pos++)
                {
                    int n = DLL_DuelGetCardNum(p, pos);
                    if (pos < Hand)
                    {
                        // a zone holds one card (n counts Xyz materials too, which have no index here)
                        n = Math.Min(n, 1);
                    }
                    for (int i = 0; i < n && i < 80; i++)
                    {
                        int uid = DLL_DuelGetCardUniqueID(p, pos, i);
                        if (uid <= 0 || d.ContainsKey(uid)) continue;
                        Loc l = new Loc { player = p, pos = pos, index = i };
                        l.cardId = (int)(DLL_DuelGetCardIDByUniqueID2(uid) & 0xFFFF);
                        l.faceUp = pos == Hand ? DLL_DuelGetHandCardOpen(p, i) : DLL_DuelGetCardFace(p, pos, i) != 0;
                        d[uid] = l;
                    }
                }
            }
            return d;
        }

        static bool Visible(Loc l)
        {
            if (l.cardId <= 0) return false;
            if (l.player == me) return true;
            switch (l.pos)
            {
                case Grave: return true;
                case Hand: return l.faceUp;
                case Deck: case Extra: return false;
                default: return l.faceUp;
            }
        }

        static string Who(int player)
        {
            return player == me ? "me" : "opp";
        }

        static string Zone(int pos)
        {
            if (pos <= MonsterLast) return "field";
            if (pos <= FieldZone) return "field";
            switch (pos)
            {
                case Hand: return "hand";
                case Extra: return "Extra Deck";
                case Deck: return "Deck";
                case Grave: return "GY";
                case Banish: return "banishment";
            }
            return "?";
        }

        static bool OnField(int pos)
        {
            return pos <= FieldZone;
        }

        static void Poll()
        {
            Dictionary<int, Loc> cur = Snapshot();
            List<string> lines = new List<string>();

            // turn / phase
            int turn = (int)DLL_DuelGetTurnNum();
            int turnPlayer = DLL_DuelWhichTurnNow();
            uint phase = DLL_DuelGetCurrentPhase();
            if (turn != prevTurn && turn > 0)
            {
                lines.Add(Log(turnPlayer, "turn", "Turn " + (turn + 1) + (turnPlayer == me ? " · Your turn" : " · Opponent's turn"), 0));
            }

            // engine events since the last poll (attacks, activations)
            HashSet<int> chained = new HashSet<int>();
            List<int[]> evs;
            lock (evLock)
            {
                evs = new List<int[]>(events);
                events.Clear();
            }
            foreach (int[] ev in evs)
            {
                if (debug)
                {
                    Console.WriteLine("[DuelFeed] ev " + (DuelViewType)ev[0] + " " + ev[1] + " " + ev[2] + " " + ev[3]);
                }
                string line = EventLine(ev, cur, chained);
                if (line != null) lines.Add(line);
            }

            // card movements
            foreach (KeyValuePair<int, Loc> kv in cur)
            {
                Loc now = kv.Value;
                Loc was;
                bool known = prev.TryGetValue(kv.Key, out was);
                if (known && was.player == now.player && was.pos == now.pos && was.faceUp == now.faceUp)
                {
                    continue;
                }
                if (chained.Contains(kv.Key) && OnField(now.pos) && now.pos > MonsterLast && now.faceUp)
                {
                    continue; // already logged as a chain activation
                }
                string text = Describe(known, was, now, phase == 0 && now.player == turnPlayer);
                if (text != null)
                {
                    lines.Add(Log(now.player, "move", text, Visible(now) ? now.cardId : (known && Visible(was) ? was.cardId : 0)));
                }
            }

            // life points
            for (int p = 0; p < 2; p++)
            {
                int lp = DLL_DuelGetLP(p);
                if (lp != prevLp[p])
                {
                    int delta = lp - prevLp[p];
                    lines.Add(Log(p, delta < 0 ? "damage" : "heal",
                        (p == me ? "You" : "Opponent") + (delta < 0 ? " lost " + (-delta) : " gained " + delta) + " LP  (" + lp + ")", 0));
                    prevLp[p] = lp;
                }
            }

            if (debug && (lines.Count > 0 || evs.Count > 0))
            {
                DumpSnapshot("poll", cur);
            }

            prev = cur;
            prevTurn = turn;
            prevTurnPlayer = turnPlayer;
            prevPhase = phase;
            foreach (string l in lines)
            {
                Companion.Post(l);
            }
            string state = State(cur, turn, turnPlayer, phase);
            if (state != lastState)
            {
                lastState = state;
                Companion.Post(state, Duel);
            }
        }

        /// <summary>Log line for an engine event: chain activations, attacks, the end of the duel.</summary>
        static string EventLine(int[] ev, Dictionary<int, Loc> cur, HashSet<int> chained)
        {
            DuelViewType type = (DuelViewType)ev[0];
            if (type == DuelViewType.ChainSet)
            {
                // param1 = player (+flags << 8), param3 = uniqueId << 16 | chain link
                int player = ev[1] & 0xFF, uid = (int)((uint)ev[3] >> 16), link = ev[3] & 0xFFFF;
                int cardId = (int)(DLL_DuelGetCardIDByUniqueID2(uid) & 0xFFFF);
                chained.Add(uid);
                string who = player == me ? "You" : "Opponent";
                string name = cardId > 0 ? "\"" + CardFeed.Name(cardId) + "\"" : "a card";
                return Log(player, "chain", (link > 1 ? "Chain " + link + " · " : "") + who + " activated " + name, cardId);
            }
            if (type == DuelViewType.BattleAttack && ev[3] == -1)
            {
                // param1 = player | attacker zone << 8
                int player = ev[1] & 0xFF, zone = (ev[1] >> 8) & 0xFF;
                Loc attacker = default(Loc);
                bool found = false, defenders = false;
                foreach (Loc l in cur.Values)
                {
                    if (l.player == player && l.pos == zone) { attacker = l; found = true; }
                    if (l.player != player && l.pos <= MonsterLast) defenders = true;
                }
                if (!found) foreach (Loc l in prev.Values) if (l.player == player && l.pos == zone) { attacker = l; found = true; }
                string name = found && attacker.cardId > 0 ? "\"" + CardFeed.Name(attacker.cardId) + "\"" : (player == me ? "Your monster" : "Opponent's monster");
                return Log(player, "attack", "⚔ " + name + (defenders ? " attacks" : " attacks directly"), found ? attacker.cardId : 0);
            }
            if (type == DuelViewType.DuelEnd)
            {
                int r = DLL_DuelGetDuelResult();
                string text = r == (int)DuelResultType.Win ? "Duel over · You win!" : r == (int)DuelResultType.Lose ? "Duel over · You lose"
                    : r == (int)DuelResultType.Draw ? "Duel over · Draw" : "Duel over";
                return Log(me, "turn", text, 0);
            }
            return null;
        }

        static string Describe(bool known, Loc was, Loc now, bool drawPhase)
        {
            string who = now.player == me ? "You" : "Opponent";
            string name = Visible(now) ? "\"" + CardFeed.Name(now.cardId) + "\"" : null;
            string wasName = known && Visible(was) ? "\"" + CardFeed.Name(was.cardId) + "\"" : null;
            string any = name ?? wasName;
            if (!known)
            {
                // tokens and cards that appear out of nowhere
                return OnField(now.pos) && name != null ? name + " appeared on the field" : null;
            }
            if (was.pos == now.pos && was.player == now.player)
            {
                // flipped in place
                if (OnField(now.pos) && now.faceUp && !was.faceUp)
                {
                    return who + (now.pos <= MonsterLast ? " flipped " : " activated ") + (name ?? "a card");
                }
                if (now.pos == Hand && now.faceUp && !was.faceUp)
                {
                    return who + " revealed " + (name ?? "a card");
                }
                return null;
            }
            if (now.pos == Hand && was.pos == Hand)
            {
                return null;
            }
            switch (now.pos)
            {
                case Hand:
                    if (was.pos == Deck && drawPhase) return now.player == me ? "You drew " + (name ?? "a card") : "Opponent drew a card";
                    if (was.pos == Deck) return now.player == me ? "You added " + (name ?? "a card") + " to your hand"
                        : "Opponent added " + (name ?? "a card") + " to their hand";
                    return (any ?? "A card") + " returned to " + (now.player == me ? "your" : "the opponent's") + " hand";
                case Deck:
                    return (any ?? "A card") + " was shuffled into " + (now.player == me ? "your" : "the opponent's") + " Deck";
                case Extra:
                    return was.pos == Deck ? null : (any ?? "A card") + " returned to the Extra Deck";
                case Grave:
                    if (was.pos == Hand) return who + " discarded " + (any ?? "a card");
                    if (was.pos == Deck) return (any ?? "A card") + " was sent from the Deck to the GY";
                    return (any ?? "A card") + " went to the GY";
                case Banish:
                    return (any ?? "A card") + " was banished" + (now.faceUp ? "" : " face-down");
            }
            // onto the field
            if (now.pos <= MonsterLast)
            {
                if (OnField(was.pos)) return (any ?? "A monster") + " moved";
                if (!now.faceUp) return who + " set a monster";
                string from = was.pos == Hand ? "" : " from the " + Zone(was.pos);
                return who + " summoned " + (name ?? "a monster") + from;
            }
            if (OnField(was.pos)) return null;
            if (!now.faceUp) return who + " set a card";
            if (now.pos == FieldZone) return who + " activated the Field Spell " + (name ?? "");
            return who + " activated " + (name ?? "a card");
        }

        static string Log(int player, string kind, string text, int cardId)
        {
            StringBuilder sb = new StringBuilder(160);
            sb.Append("{\"type\":\"log\",\"seq\":").Append(++logSeq);
            sb.Append(",\"who\":\"").Append(Who(player)).Append('"');
            sb.Append(",\"kind\":\"").Append(kind).Append('"');
            if (cardId > 0) sb.Append(",\"id\":").Append(cardId);
            Companion.Field(sb, "text", text);
            return sb.Append('}').ToString();
        }

        static string State(Dictionary<int, Loc> cur, int turn, int turnPlayer, uint phase)
        {
            StringBuilder sb = new StringBuilder(1024);
            sb.Append("{\"type\":\"duel\",\"active\":true,\"turn\":").Append(turn + 1);
            sb.Append(",\"turnPlayer\":\"").Append(Who(turnPlayer)).Append('"');
            sb.Append(",\"phase\":").Append(phase);
            for (int p = 0; p < 2; p++)
            {
                int player = p == 0 ? me : 1 - me;
                sb.Append(",\"").Append(p == 0 ? "me" : "opp").Append("\":{");
                sb.Append("\"lp\":").Append(DLL_DuelGetLP(player));
                sb.Append(",\"hand\":").Append(DLL_DuelGetCardNum(player, Hand));
                sb.Append(",\"deck\":").Append(DLL_DuelGetCardNum(player, Deck));
                sb.Append(",\"extra\":").Append(DLL_DuelGetCardNum(player, Extra));
                Pile(sb, cur, player, Grave, "gy");
                Pile(sb, cur, player, Banish, "ban");
                if (player == me) Pile(sb, cur, player, Extra, "extraList");
                if (player == me) Pile(sb, cur, player, Hand, "handList");
                Pile(sb, cur, player, -1, "field");
                sb.Append('}');
            }
            return sb.Append('}').ToString();
        }

        /// <summary>,"key":[{"id":..,"n":"name"},...] in pile order (top first); pos -1 = all field zones.</summary>
        static void Pile(StringBuilder sb, Dictionary<int, Loc> cur, int player, int pos, string key)
        {
            List<Loc> cards = new List<Loc>();
            foreach (Loc l in cur.Values)
            {
                if (l.player == player && (pos < 0 ? OnField(l.pos) : l.pos == pos)) cards.Add(l);
            }
            cards.Sort((a, b) => pos < 0 ? a.pos.CompareTo(b.pos) : pos == Hand ? a.index.CompareTo(b.index) : b.index.CompareTo(a.index));
            sb.Append(",\"").Append(key).Append("\":[");
            bool first = true;
            foreach (Loc l in cards)
            {
                if (!first) sb.Append(',');
                first = false;
                bool vis = Visible(l);
                sb.Append("{\"id\":").Append(vis ? l.cardId : 0);
                if (pos < 0) sb.Append(",\"z\":").Append(l.pos).Append(",\"up\":").Append(l.faceUp ? "true" : "false");
                Companion.Field(sb, "n", vis ? CardFeed.Name(l.cardId) : "");
                sb.Append('}');
            }
            sb.Append(']');
        }

        static void DumpSnapshot(string tag, Dictionary<int, Loc> d)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("[DuelFeed] ").Append(tag).Append(" me=").Append(me).Append(" turn=").Append(DLL_DuelGetTurnNum())
                .Append(" tp=").Append(DLL_DuelWhichTurnNow()).Append(" phase=").Append(DLL_DuelGetCurrentPhase())
                .Append(" lp=").Append(DLL_DuelGetLP(0)).Append('/').Append(DLL_DuelGetLP(1));
            for (int p = 0; p < 2; p++)
            {
                sb.Append("\n  p").Append(p).Append(':');
                for (int pos = 0; pos < PosCount; pos++)
                {
                    int n = DLL_DuelGetCardNum(p, pos);
                    if (n != 0) sb.Append(' ').Append(pos).Append('=').Append(n);
                }
            }
            foreach (KeyValuePair<int, Loc> kv in d)
            {
                Loc l = kv.Value;
                if (l.pos == Deck) continue;
                sb.Append("\n  uid ").Append(kv.Key).Append(" p").Append(l.player).Append(" pos ").Append(l.pos).Append('.').Append(l.index)
                    .Append(" card ").Append(l.cardId).Append(l.faceUp ? " up" : " down");
            }
            Console.WriteLine(sb.ToString());
        }
    }
}
