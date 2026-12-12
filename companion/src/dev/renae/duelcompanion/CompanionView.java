package dev.renae.duelcompanion;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.text.TextUtils;
import android.util.LruCache;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/**
 * The bottom-screen companion. Outside duels: the card being looked at (drawn face + full text) and recently
 * viewed cards. In a duel: both players' life points, hand/deck/Extra/GY/banished counts and whose turn and phase
 * it is, a running duel log, and browsable graveyards / banished piles / your Extra Deck. Tapping any card name
 * shows that card.
 */
class CompanionView extends FrameLayout {
    static final int BG = 0xFF0E1320;
    static final int PANEL = 0xFF182036;
    static final int PANEL_HI = 0xFF2A3658;
    static final int TEXT = 0xFFF2F4FA;
    static final int DIM = 0xFF9AA6C2;
    static final int GOLD = 0xFFE8C547;
    static final int SPELL_GREEN = 0xFF1D9A7F;
    static final int ME = 0xFF4F8EF7;
    static final int OPP = 0xFFE5484D;
    static final int MAX_HISTORY = 30;
    static final int MAX_LOG = 250;
    static final int START_LP = 8000;

    interface Requester {
        void request(int cardId);
    }

    final float dp;
    final Requester requester;
    final CardFace face;
    final TextView name, meta, stats, pendulum, desc;
    final ScrollView descScroll;
    final PlayerStrip meStrip, oppStrip;
    final TextView sideTitle, sideBack;
    final ScrollView sideScroll;
    final LinearLayout sideList;
    final View dimmed;
    final List<JSONObject> history = new ArrayList<>();
    final List<JSONObject> log = new ArrayList<>();
    final LruCache<Integer, Bitmap> art = new LruCache<>(48);
    int shownId = -1;
    boolean inDuel;
    JSONObject duel;

    enum Side { RECENT, LOG, PILE }

    Side side = Side.RECENT;
    String pileOwner, pileKey, pileTitle;

    CompanionView(Context ctx, Requester requester) {
        super(ctx);
        this.requester = requester;
        dp = ctx.getResources().getDisplayMetrics().density;
        setBackgroundColor(BG);

        LinearLayout root = new LinearLayout(ctx);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(px(8), px(6), px(8), px(6));
        addView(root, new LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT));

        oppStrip = new PlayerStrip(ctx, false);
        root.addView(oppStrip, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, px(46)));

        LinearLayout middle = new LinearLayout(ctx);
        middle.setOrientation(LinearLayout.HORIZONTAL);
        LinearLayout.LayoutParams mlp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1);
        mlp.topMargin = px(6);
        mlp.bottomMargin = px(6);
        root.addView(middle, mlp);

        // card panel
        face = new CardFace(ctx);
        middle.addView(face, new LinearLayout.LayoutParams(px(126), LinearLayout.LayoutParams.MATCH_PARENT));

        LinearLayout info = new LinearLayout(ctx);
        info.setOrientation(LinearLayout.VERTICAL);
        info.setPadding(px(10), 0, px(8), 0);
        middle.addView(info, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1));

        name = text(ctx, 17, TEXT, true);
        name.setMaxLines(2);
        name.setEllipsize(TextUtils.TruncateAt.END);
        info.addView(name);
        meta = text(ctx, 12, DIM, false);
        info.addView(meta);
        stats = text(ctx, 13, GOLD, true);
        stats.setPadding(0, 0, 0, px(4));
        info.addView(stats);
        pendulum = text(ctx, 12, TEXT, false);
        pendulum.setPadding(px(8), px(4), px(8), px(4));
        pendulum.setBackground(round(0x33_1D9A7F, px(6)));
        LinearLayout.LayoutParams plp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        plp.bottomMargin = px(4);
        info.addView(pendulum, plp);
        descScroll = new ScrollView(ctx);
        descScroll.setBackground(round(PANEL, px(8)));
        desc = text(ctx, 13, TEXT, false);
        desc.setLineSpacing(0, 1.15f);
        desc.setPadding(px(9), px(7), px(9), px(7));
        descScroll.addView(desc);
        info.addView(descScroll, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1));

        // side column: recent cards / duel log / a pile
        LinearLayout sideCol = new LinearLayout(ctx);
        sideCol.setOrientation(LinearLayout.VERTICAL);
        sideCol.setBackground(round(PANEL, px(8)));
        middle.addView(sideCol, new LinearLayout.LayoutParams(px(196), LinearLayout.LayoutParams.MATCH_PARENT));

        LinearLayout header = new LinearLayout(ctx);
        header.setOrientation(LinearLayout.HORIZONTAL);
        header.setGravity(Gravity.CENTER_VERTICAL);
        header.setPadding(px(10), px(6), px(4), px(4));
        sideBack = text(ctx, 12, GOLD, true);
        sideBack.setText("‹ LOG  ");
        sideBack.setOnClickListener(v -> showSide(Side.LOG));
        header.addView(sideBack);
        sideTitle = text(ctx, 11, DIM, true);
        sideTitle.setLetterSpacing(0.12f);
        sideTitle.setSingleLine(true);
        sideTitle.setEllipsize(TextUtils.TruncateAt.END);
        header.addView(sideTitle, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1));
        TextView hide = text(ctx, 15, DIM, true);
        hide.setText("◐");
        hide.setGravity(Gravity.CENTER);
        hide.setOnClickListener(v -> setDimmed(true));
        header.addView(hide, new LinearLayout.LayoutParams(px(30), px(24)));
        sideCol.addView(header);

        sideScroll = new ScrollView(ctx);
        sideList = new LinearLayout(ctx);
        sideList.setOrientation(LinearLayout.VERTICAL);
        sideList.setPadding(px(6), 0, px(6), px(6));
        sideScroll.addView(sideList);
        sideCol.addView(sideScroll, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1));

        meStrip = new PlayerStrip(ctx, true);
        root.addView(meStrip, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, px(46)));

        // dimmed: a black screen (saves power); tap to bring the companion back
        TextView d = text(ctx, 12, 0xFF3A4260, false);
        d.setText("Duel Companion hidden · tap to show");
        d.setGravity(Gravity.CENTER);
        d.setBackgroundColor(0xFF000000);
        d.setOnClickListener(v -> setDimmed(false));
        dimmed = d;
        dimmed.setVisibility(GONE);
        addView(dimmed, new LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT));

        setInDuel(false);
        showWaiting();
        refreshSide();
    }

    int px(float v) {
        return Math.round(v * dp);
    }

    TextView text(Context ctx, float sp, int color, boolean bold) {
        TextView t = new TextView(ctx);
        t.setTextSize(sp);
        t.setTextColor(color);
        if (bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        return t;
    }

    static GradientDrawable round(int color, float radius) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(color);
        g.setCornerRadius(radius);
        return g;
    }

    void setDimmed(boolean on) {
        dimmed.setVisibility(on ? VISIBLE : GONE);
    }

    void showWaiting() {
        face.setCard(null);
        name.setText("Duel Companion");
        meta.setText("");
        stats.setText("");
        stats.setVisibility(GONE);
        pendulum.setVisibility(GONE);
        desc.setText("Look at a card (hand, field, deck editor, card lists, packs) and its full text shows up here.\n\n"
                + "In a duel this screen tracks life points, turns and piles, keeps a duel log, and lets you browse "
                + "both graveyards, banished cards and your Extra Deck. Tap any card name to read it.\n\n"
                + "◐ blacks this screen out; tap it to bring the companion back.");
    }

    // ---- messages from the game ----

    void onMessage(JSONObject msg) {
        switch (msg.optString("type")) {
            case "card":
                show(msg);
                final int id = msg.optInt("id");
                if (msg.optBoolean("requested")) {
                    remember(msg);
                } else {
                    // only cards that stay in view go into history (detail views also look up their neighbours)
                    postDelayed(() -> {
                        if (shownId == id) remember(msg);
                    }, 400);
                }
                break;
            case "duelStart":
                log.clear();
                duel = null;
                setInDuel(true);
                showSide(Side.LOG);
                break;
            case "duel":
                if (!msg.optBoolean("active")) {
                    if (inDuel) {
                        setInDuel(false);
                        showSide(Side.RECENT);
                    }
                    break;
                }
                duel = msg;
                if (!inDuel) {
                    setInDuel(true);
                    showSide(Side.LOG);
                }
                updateDuel();
                break;
            case "log":
                log.add(0, msg);
                while (log.size() > MAX_LOG) log.remove(log.size() - 1);
                if (side == Side.LOG) {
                    if (log.size() == 1) sideList.removeAllViews();
                    sideList.addView(logRow(msg), 0);
                    while (sideList.getChildCount() > MAX_LOG) sideList.removeViewAt(sideList.getChildCount() - 1);
                    sideScroll.scrollTo(0, 0);
                }
                break;
        }
    }

    void onArt(int id, Bitmap b) {
        art.put(id, b);
        if (id == shownId) face.setArt(b);
    }

    // ---- card panel ----

    void show(JSONObject c) {
        shownId = c.optInt("id");
        face.setCard(c);
        face.setArt(art.get(shownId));
        name.setText(c.optString("name"));
        int frame = c.optInt("frame");
        boolean spell = frame == 7, trap = frame == 8;
        if (spell || trap) {
            meta.setText("[" + spellTrapLabel(c) + "]");
            stats.setText("");
            stats.setVisibility(GONE);
        } else {
            meta.setText("[" + c.optString("typeText") + c.optString("kindText") + "]   " + c.optString("attrText"));
            stats.setVisibility(VISIBLE);
            stats.setText(levelText(c) + "\nATK " + num(c.optInt("atk"))
                    + (isLink(c) ? "" : "  ·  DEF " + num(c.optInt("def"))));
        }
        String pend = c.optString("pendDesc");
        if (!pend.isEmpty() && isPendulum(frame)) {
            pendulum.setVisibility(VISIBLE);
            pendulum.setText("Scale " + c.optInt("scale") + "  ·  " + pend);
        } else {
            pendulum.setVisibility(GONE);
        }
        desc.setText(c.optString("desc"));
        descScroll.scrollTo(0, 0);
        if (side == Side.RECENT) refreshSide();
    }

    void remember(JSONObject c) {
        int id = c.optInt("id");
        for (int i = 0; i < history.size(); i++) {
            if (history.get(i).optInt("id") == id) {
                history.remove(i);
                break;
            }
        }
        history.add(0, c);
        while (history.size() > MAX_HISTORY) history.remove(history.size() - 1);
        if (side == Side.RECENT) refreshSide();
    }

    // ---- side column ----

    void showSide(Side s) {
        side = s;
        refreshSide();
        sideScroll.scrollTo(0, 0);
    }

    void refreshSide() {
        sideList.removeAllViews();
        sideBack.setVisibility(side == Side.PILE ? VISIBLE : GONE);
        switch (side) {
            case RECENT:
                sideTitle.setText("RECENT CARDS");
                for (JSONObject h : history) {
                    sideList.addView(cardRow(h.optInt("id"), h.optString("name"), CardFace.frameColor(h.optInt("frame")),
                            h.optInt("id") == shownId));
                }
                if (history.isEmpty()) sideList.addView(note("Cards you look at are listed here."));
                break;
            case LOG:
                sideTitle.setText("DUEL LOG");
                for (JSONObject l : log) sideList.addView(logRow(l));
                if (log.isEmpty()) sideList.addView(note("Waiting for the first move…"));
                break;
            case PILE:
                sideTitle.setText(pileTitle);
                JSONObject owner = duel == null ? null : duel.optJSONObject(pileOwner);
                JSONArray cards = owner == null ? null : owner.optJSONArray(pileKey);
                int n = cards == null ? 0 : cards.length();
                for (int i = 0; i < n; i++) {
                    JSONObject c = cards.optJSONObject(i);
                    int id = c.optInt("id");
                    sideList.addView(cardRow(id, id > 0 ? c.optString("n") : "Face-down card",
                            "me".equals(pileOwner) ? ME : OPP, id == shownId));
                }
                if (n == 0) sideList.addView(note("Empty."));
                break;
        }
    }

    TextView note(String s) {
        TextView t = text(getContext(), 12, DIM, false);
        t.setText(s);
        t.setPadding(px(4), px(6), px(4), px(6));
        return t;
    }

    View cardRow(int id, String label, int accent, boolean selected) {
        TextView t = text(getContext(), 13, id > 0 ? TEXT : DIM, false);
        t.setText(label);
        t.setSingleLine(true);
        t.setEllipsize(TextUtils.TruncateAt.END);
        t.setPadding(px(9), px(6), px(6), px(6));
        GradientDrawable g = round(selected ? PANEL_HI : 0xFF1F2842, px(6));
        g.setStroke(px(1), accent);
        t.setBackground(g);
        if (id > 0) t.setOnClickListener(v -> requester.request(id));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.topMargin = px(4);
        t.setLayoutParams(lp);
        return t;
    }

    View logRow(JSONObject l) {
        String kind = l.optString("kind");
        boolean mine = "me".equals(l.optString("who"));
        TextView t = text(getContext(), 12, TEXT, "turn".equals(kind));
        t.setText(l.optString("text"));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.topMargin = px(3);
        if ("turn".equals(kind)) {
            t.setTextColor(mine ? ME : OPP);
            t.setGravity(Gravity.CENTER);
            t.setPadding(0, px(6), 0, px(2));
            lp.topMargin = px(6);
        } else {
            t.setPadding(px(8), px(4), px(6), px(4));
            t.setBackground(round("damage".equals(kind) ? 0x33E5484D : "heal".equals(kind) ? 0x333FAE5A
                    : "chain".equals(kind) ? 0x331D9A7F : "attack".equals(kind) ? 0x33E8C547 : 0xFF1F2842, px(5)));
            // a coloured edge marks whose action it was
            t.setCompoundDrawablesRelative(edge(mine ? ME : OPP), null, null, null);
            t.setCompoundDrawablePadding(px(7));
        }
        final int id = l.optInt("id");
        if (id > 0) {
            t.setOnClickListener(v -> requester.request(id));
        }
        t.setLayoutParams(lp);
        return t;
    }

    GradientDrawable edge(int color) {
        GradientDrawable g = round(color, px(2));
        g.setBounds(0, 0, px(3), px(16));
        return g;
    }

    void openPile(String owner, String key, String title) {
        pileOwner = owner;
        pileKey = key;
        pileTitle = title;
        showSide(Side.PILE);
    }

    // ---- duel strips ----

    void setInDuel(boolean on) {
        inDuel = on;
        meStrip.setVisibility(on ? VISIBLE : GONE);
        oppStrip.setVisibility(on ? VISIBLE : GONE);
    }

    void updateDuel() {
        String tp = duel.optString("turnPlayer");
        String phase = phaseName(duel.optInt("phase"));
        meStrip.update(duel.optJSONObject("me"), "me".equals(tp), duel.optInt("turn"), phase);
        oppStrip.update(duel.optJSONObject("opp"), "opp".equals(tp), duel.optInt("turn"), phase);
        if (side == Side.PILE) refreshSide();
    }

    static String phaseName(int p) {
        switch (p) {
            case 0: return "Draw Phase";
            case 1: return "Standby Phase";
            case 2: return "Main Phase 1";
            case 3: return "Battle Phase";
            case 4: return "Main Phase 2";
            case 5: return "End Phase";
            default: return "";
        }
    }

    /** One player's row: LP with a bar, turn/phase when it is their turn, and pile chips. */
    class PlayerStrip extends LinearLayout {
        final boolean mine;
        final TextView label, lp, turnInfo;
        final LpBar bar;
        final TextView hand, deck, extra, gy, ban;

        PlayerStrip(Context ctx, boolean mine) {
            super(ctx);
            this.mine = mine;
            setOrientation(HORIZONTAL);
            setGravity(Gravity.CENTER_VERTICAL);
            setPadding(px(10), 0, px(6), 0);
            setBackground(round(PANEL, px(8)));
            int accent = mine ? ME : OPP;

            label = text(ctx, 11, accent, true);
            label.setText(mine ? "YOU" : "OPP");
            label.setLetterSpacing(0.1f);
            addView(label, new LayoutParams(px(34), LayoutParams.WRAP_CONTENT));

            LinearLayout lpCol = new LinearLayout(ctx);
            lpCol.setOrientation(VERTICAL);
            lp = text(ctx, 19, TEXT, true);
            lpCol.addView(lp);
            bar = new LpBar(ctx, accent);
            lpCol.addView(bar, new LayoutParams(px(84), px(4)));
            addView(lpCol, new LayoutParams(px(92), LayoutParams.WRAP_CONTENT));

            turnInfo = text(ctx, 11, GOLD, true);
            turnInfo.setSingleLine(true);
            turnInfo.setEllipsize(TextUtils.TruncateAt.END);
            addView(turnInfo, new LayoutParams(0, LayoutParams.WRAP_CONTENT, 1));

            hand = chip(ctx, "Hand", mine ? v -> openPile("me", "handList", "YOUR HAND") : null);
            deck = chip(ctx, "Deck", null);
            extra = chip(ctx, "Extra", mine ? v -> openPile("me", "extraList", "YOUR EXTRA DECK") : null);
            gy = chip(ctx, "GY", v -> openPile(mine ? "me" : "opp", "gy", mine ? "YOUR GRAVEYARD" : "OPPONENT'S GRAVEYARD"));
            ban = chip(ctx, "Ban", v -> openPile(mine ? "me" : "opp", "ban", mine ? "YOUR BANISHED" : "OPPONENT'S BANISHED"));
        }

        TextView chip(Context ctx, String what, OnClickListener click) {
            TextView t = text(ctx, 12, click != null ? TEXT : DIM, click != null);
            t.setGravity(Gravity.CENTER);
            t.setPadding(px(7), px(4), px(7), px(4));
            GradientDrawable g = round(0xFF1F2842, px(12));
            if (click != null) g.setStroke(px(1), 0xFF3A4670);
            t.setBackground(g);
            t.setTag(what);
            if (click != null) t.setOnClickListener(click);
            LayoutParams lp = new LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT);
            lp.leftMargin = px(4);
            addView(t, lp);
            return t;
        }

        void update(JSONObject p, boolean theirTurn, int turn, String phase) {
            if (p == null) return;
            int life = p.optInt("lp");
            lp.setText(String.valueOf(life));
            bar.set(life / (float) Math.max(START_LP, life));
            turnInfo.setText(theirTurn ? "▶ T" + turn + " · " + phase : "");
            setBackground(round(theirTurn ? 0xFF1C2747 : PANEL, px(8)));
            set(hand, p.optInt("hand"));
            set(deck, p.optInt("deck"));
            set(extra, p.optInt("extra"));
            set(gy, len(p, "gy"));
            set(ban, len(p, "ban"));
        }

        int len(JSONObject p, String k) {
            JSONArray a = p.optJSONArray(k);
            return a == null ? 0 : a.length();
        }

        void set(TextView chip, int n) {
            chip.setText(chip.getTag() + " " + n);
        }
    }

    static class LpBar extends View {
        final android.graphics.Paint p = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        final int color;
        float frac = 1;

        LpBar(Context ctx, int color) {
            super(ctx);
            this.color = color;
        }

        void set(float f) {
            frac = Math.max(0, Math.min(1, f));
            invalidate();
        }

        @Override
        protected void onDraw(android.graphics.Canvas c) {
            float h = getHeight(), w = getWidth();
            p.setColor(0xFF2A3350);
            c.drawRoundRect(0, 0, w, h, h / 2, h / 2, p);
            p.setColor(frac > 0.5f ? color : frac > 0.25f ? GOLD : OPP);
            c.drawRoundRect(0, 0, w * frac, h, h / 2, h / 2, p);
        }
    }

    // ---- card helpers (also used by CardFace) ----

    /** "Normal Spell", "Quick-Play Spell", "Counter Trap", ... */
    static String spellTrapLabel(JSONObject c) {
        String icon = c.optString("iconText");
        return (icon.isEmpty() ? "Normal" : icon) + (c.optInt("frame") == 7 ? " Spell" : " Trap");
    }

    static boolean isLink(JSONObject c) {
        return c.optInt("frame") == 18;
    }

    static boolean isXyz(int frame) {
        return frame == 12 || frame == 15;
    }

    static boolean isPendulum(int frame) {
        return frame == 13 || frame == 14 || frame == 15 || frame == 16 || frame == 17 || frame == 19;
    }

    static String levelText(JSONObject c) {
        if (isLink(c)) return "LINK-" + c.optInt("link");
        boolean xyz = isXyz(c.optInt("frame"));
        int count = c.optInt(xyz ? "rank" : "level");
        StringBuilder text = new StringBuilder(xyz ? "Rank " : "Level ").append(count);
        if (count > 0) {
            text.append(' ');
            for (int i = 0; i < Math.min(count, 13); i++) text.append('★');
        }
        return text.toString();
    }

    static String num(int v) {
        return v < 0 ? "?" : String.valueOf(v);
    }
}
