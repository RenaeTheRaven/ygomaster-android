package dev.renae.duelcompanion;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.util.Base64;
import android.util.LruCache;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/** The bottom-screen panel: a drawn card face, the card's full text, and recently viewed cards. */
class CompanionView extends FrameLayout {
    static final int BG = 0xFF0E1320;
    static final int PANEL = 0xFF182036;
    static final int TEXT = 0xFFF2F4FA;
    static final int DIM = 0xFF9AA6C2;
    static final int GOLD = 0xFFE8C547;
    static final int SPELL_GREEN = 0xFF1D9A7F;
    static final int MAX_HISTORY = 12;

    final float dp;
    final CardFace face;
    final TextView name, meta, stats, pendulum, desc;
    final ScrollView descScroll;
    final LinearLayout historyRow;
    final HorizontalScrollView historyScroll;
    final List<JSONObject> history = new ArrayList<>();
    int shownId = -1;
    final LruCache<Integer, Bitmap> art = new LruCache<>(40);

    CompanionView(Context ctx, Runnable onHide) {
        super(ctx);
        dp = ctx.getResources().getDisplayMetrics().density;
        setBackgroundColor(BG);

        LinearLayout root = new LinearLayout(ctx);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(px(14), px(12), px(14), px(10));
        addView(root, new LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT));

        LinearLayout main = new LinearLayout(ctx);
        main.setOrientation(LinearLayout.HORIZONTAL);
        root.addView(main, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1));

        face = new CardFace(ctx);
        main.addView(face, new LinearLayout.LayoutParams(px(208), LinearLayout.LayoutParams.MATCH_PARENT));

        LinearLayout info = new LinearLayout(ctx);
        info.setOrientation(LinearLayout.VERTICAL);
        info.setPadding(px(16), px(2), px(30), 0);
        main.addView(info, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1));

        name = text(ctx, 23, TEXT, true);
        name.setMaxLines(2);
        name.setEllipsize(TextUtils.TruncateAt.END);
        info.addView(name);

        meta = text(ctx, 15, DIM, false);
        meta.setPadding(0, px(2), 0, px(2));
        info.addView(meta);

        stats = text(ctx, 18, GOLD, true);
        stats.setPadding(0, 0, 0, px(6));
        info.addView(stats);

        pendulum = text(ctx, 14, TEXT, false);
        pendulum.setPadding(px(10), px(6), px(10), px(6));
        pendulum.setBackground(round(0x33_1D9A7F, px(6)));
        LinearLayout.LayoutParams plp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        plp.bottomMargin = px(6);
        info.addView(pendulum, plp);

        descScroll = new ScrollView(ctx);
        descScroll.setBackground(round(PANEL, px(8)));
        descScroll.setVerticalScrollBarEnabled(true);
        desc = text(ctx, 16, TEXT, false);
        desc.setLineSpacing(0, 1.18f);
        desc.setPadding(px(12), px(10), px(12), px(10));
        descScroll.addView(desc);
        info.addView(descScroll, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1));

        TextView recent = text(ctx, 11, DIM, true);
        recent.setText("RECENT");
        recent.setLetterSpacing(0.15f);
        recent.setPadding(px(2), px(8), 0, px(4));
        root.addView(recent);

        historyScroll = new HorizontalScrollView(ctx);
        historyScroll.setHorizontalScrollBarEnabled(false);
        historyRow = new LinearLayout(ctx);
        historyRow.setOrientation(LinearLayout.HORIZONTAL);
        historyScroll.addView(historyRow);
        root.addView(historyScroll, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, px(40)));

        TextView hide = text(ctx, 18, DIM, true);
        hide.setText("✕");
        hide.setGravity(Gravity.CENTER);
        hide.setOnClickListener(v -> onHide.run());
        addView(hide, new LayoutParams(px(40), px(40), Gravity.TOP | Gravity.END));

        showWaiting();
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

    void showWaiting() {
        face.setCard(null);
        name.setText("Master Duel connected");
        meta.setText("");
        stats.setText("");
        pendulum.setVisibility(GONE);
        desc.setText("Look at a card (hand, field, deck editor, card lists) and its details show up here.\n\n"
                + "Tap a recent card below to see it again. ✕ hides this screen until the game is restarted "
                + "(or use the notification).");
    }

    void onMessage(JSONObject msg) {
        String type = msg.optString("type");
        if ("card".equals(type)) {
            show(msg);
            // only cards that stay in view go into history (detail views also look up their neighbours)
            final int id = msg.optInt("id");
            postDelayed(() -> {
                if (shownId == id) remember(msg);
            }, 400);
        } else if ("art".equals(type)) {
            try {
                byte[] jpg = Base64.decode(msg.optString("jpg"), Base64.DEFAULT);
                Bitmap b = BitmapFactory.decodeByteArray(jpg, 0, jpg.length);
                if (b != null) {
                    int id = msg.optInt("id");
                    art.put(id, b);
                    if (id == shownId) face.setArt(b);
                }
            } catch (Exception ignored) {
            }
        }
    }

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
            stats.setText(levelText(c) + "      ATK " + num(c.optInt("atk"))
                    + (isLink(c) ? "" : "   DEF " + num(c.optInt("def"))));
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
        highlightHistory();
    }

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
        if (isXyz(c.optInt("frame"))) return "Rank " + c.optInt("rank");
        return "Level " + c.optInt("level");
    }

    static String num(int v) {
        return v < 0 ? "?" : String.valueOf(v);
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
        historyRow.removeAllViews();
        for (JSONObject h : history) {
            TextView chip = text(getContext(), 13, TEXT, false);
            chip.setText(h.optString("name"));
            chip.setSingleLine(true);
            chip.setMaxWidth(px(170));
            chip.setEllipsize(TextUtils.TruncateAt.END);
            chip.setGravity(Gravity.CENTER_VERTICAL);
            chip.setPadding(px(12), 0, px(12), 0);
            chip.setTag(h);
            chip.setOnClickListener(v -> show((JSONObject) v.getTag()));
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.MATCH_PARENT);
            lp.rightMargin = px(8);
            historyRow.addView(chip, lp);
        }
        historyScroll.scrollTo(0, 0);
        highlightHistory();
    }

    void highlightHistory() {
        for (int i = 0; i < historyRow.getChildCount(); i++) {
            View chip = historyRow.getChildAt(i);
            JSONObject h = (JSONObject) chip.getTag();
            int frameColor = CardFace.frameColor(h.optInt("frame"));
            GradientDrawable g = round(h.optInt("id") == shownId ? 0xFF2A3658 : PANEL, px(20));
            g.setStroke(px(2), frameColor);
            chip.setBackground(g);
        }
    }

    /** A card drawn from its data (frame colour, name bar, attribute, level, type, stats). */
    static class CardFace extends View {
        final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        final float dp;
        JSONObject card;
        Bitmap artBitmap;
        final RectF artSrc = new RectF();
        final android.graphics.Rect src = new android.graphics.Rect();

        CardFace(Context ctx) {
            super(ctx);
            dp = ctx.getResources().getDisplayMetrics().density;
        }

        void setCard(JSONObject c) {
            card = c;
            artBitmap = null;
            invalidate();
        }

        void setArt(Bitmap b) {
            artBitmap = b;
            invalidate();
        }

        static int frameColor(int frame) {
            switch (frame) {
                case 0: case 13: return 0xFFC9A25B;   // Normal
                case 1: case 14: return 0xFFC8682E;   // Effect
                case 2: case 19: return 0xFF4F7BC0;   // Ritual
                case 3: case 17: return 0xFF8A4FA5;   // Fusion
                case 4: return 0xFF3A5FB5;            // Obelisk
                case 5: return 0xFFB53A2E;            // Slifer
                case 6: return 0xFFC9A23A;            // Ra
                case 7: return SPELL_GREEN;
                case 8: return 0xFFB03A7A;            // Trap
                case 9: return 0xFF8E8E8E;            // Token
                case 10: case 11: case 16: return 0xFFE6E6EA; // Synchro
                case 12: case 15: return 0xFF2B2B30;  // Xyz
                case 18: return 0xFF2F5FA8;           // Link
                default: return 0xFF555A66;
            }
        }

        static int attrColor(int attr) {
            switch (attr) {
                case 1: return 0xFFE8C547; // Light
                case 2: return 0xFF7A4FB5; // Dark
                case 3: return 0xFF3A8FD8; // Water
                case 4: return 0xFFD8452F; // Fire
                case 5: return 0xFF9A7442; // Earth
                case 6: return 0xFF3FAE5A; // Wind
                case 7: return 0xFFC9A23A; // Divine
                case 8: return SPELL_GREEN;
                case 9: return 0xFFB03A7A;
                default: return 0xFF777777;
            }
        }

        @Override
        protected void onDraw(Canvas cv) {
            float w = getWidth(), h = getHeight();
            float cw = Math.min(w, h * 59f / 86f), ch = cw * 86f / 59f;
            float x0 = (w - cw) / 2, y0 = (h - ch) / 2;
            RectF card = new RectF(x0, y0, x0 + cw, y0 + ch);
            float r = cw * 0.035f;

            if (this.card == null) {
                p.setShader(null);
                p.setStyle(Paint.Style.STROKE);
                p.setStrokeWidth(2 * dp);
                p.setColor(0xFF2A3658);
                cv.drawRoundRect(card, r, r, p);
                p.setStyle(Paint.Style.FILL);
                p.setColor(0xFF2A3658);
                p.setTextSize(cw * 0.1f);
                p.setTextAlign(Paint.Align.CENTER);
                cv.drawText("?", card.centerX(), card.centerY() + cw * 0.035f, p);
                return;
            }
            int frame = this.card.optInt("frame");
            int fc = frameColor(frame);
            boolean pend = CompanionView.isPendulum(frame);
            boolean dark = frame == 12 || frame == 15;
            boolean light = frame == 10 || frame == 11 || frame == 16;

            // frame
            p.setStyle(Paint.Style.FILL);
            if (pend) {
                p.setShader(new LinearGradient(0, card.top, 0, card.bottom,
                        new int[]{fc, fc, SPELL_GREEN, SPELL_GREEN}, new float[]{0, 0.5f, 0.5f, 1}, Shader.TileMode.CLAMP));
            } else {
                p.setShader(new LinearGradient(card.left, card.top, card.right, card.bottom,
                        lighten(fc, 0.12f), darken(fc, 0.18f), Shader.TileMode.CLAMP));
            }
            cv.drawRoundRect(card, r, r, p);
            p.setShader(null);

            float m = cw * 0.06f;
            // name bar
            RectF nameBar = new RectF(card.left + m, card.top + m, card.right - m, card.top + m + cw * 0.13f);
            p.setColor(dark ? 0x55FFFFFF : 0x33000000);
            cv.drawRoundRect(nameBar, r / 2, r / 2, p);
            String nm = this.card.optString("name");
            p.setColor(dark ? Color.WHITE : light ? 0xFF1A1A1A : 0xFF101010);
            p.setTypeface(Typeface.DEFAULT_BOLD);
            p.setTextAlign(Paint.Align.LEFT);
            float avail = nameBar.width() - cw * 0.16f;
            float ts = cw * 0.075f;
            p.setTextSize(ts);
            while (p.measureText(nm) > avail && ts > cw * 0.035f) {
                ts *= 0.92f;
                p.setTextSize(ts);
            }
            cv.drawText(nm, nameBar.left + cw * 0.025f, nameBar.centerY() + ts * 0.35f, p);

            // attribute
            int attr = this.card.optInt("attr");
            float ar = nameBar.height() * 0.42f;
            float ax = nameBar.right - ar - cw * 0.015f, ay = nameBar.centerY();
            p.setColor(attrColor(attr));
            cv.drawCircle(ax, ay, ar, p);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(dp);
            p.setColor(0xCCFFFFFF);
            cv.drawCircle(ax, ay, ar, p);
            p.setStyle(Paint.Style.FILL);
            String at = this.card.optString("attrText");
            p.setColor(Color.WHITE);
            p.setTextAlign(Paint.Align.CENTER);
            p.setTextSize(ar * 0.9f);
            cv.drawText(at.isEmpty() ? "" : at.substring(0, 1), ax, ay + ar * 0.32f, p);

            // level / rank / link row
            float rowY = nameBar.bottom + cw * 0.07f;
            boolean monster = frame != 7 && frame != 8;
            p.setTextSize(cw * 0.07f);
            if (monster) {
                if (CompanionView.isLink(this.card)) {
                    p.setTextAlign(Paint.Align.RIGHT);
                    p.setColor(dark ? Color.WHITE : 0xFF101010);
                    cv.drawText("LINK-" + this.card.optInt("link"), nameBar.right, rowY + cw * 0.02f, p);
                } else {
                    int n = CompanionView.isXyz(frame) ? this.card.optInt("rank") : this.card.optInt("level");
                    float sr = cw * 0.03f;
                    for (int i = 0; i < Math.min(n, 13); i++) {
                        float sx = CompanionView.isXyz(frame) ? nameBar.left + sr + i * sr * 2.3f : nameBar.right - sr - i * sr * 2.3f;
                        p.setColor(CompanionView.isXyz(frame) ? 0xFF101010 : 0xFFD8452F);
                        cv.drawCircle(sx, rowY, sr, p);
                        p.setColor(0xFFF2D04A);
                        cv.drawCircle(sx, rowY, sr * 0.55f, p);
                    }
                }
            } else {
                p.setTextAlign(Paint.Align.RIGHT);
                p.setColor(0xFF101010);
                cv.drawText("[" + CompanionView.spellTrapLabel(this.card) + "]", nameBar.right, rowY + cw * 0.02f, p);
            }

            // art window (no art is sent, so a tinted panel with the card's type)
            RectF art = new RectF(card.left + cw * 0.12f, rowY + cw * 0.06f, card.right - cw * 0.12f, rowY + cw * 0.06f + cw * 0.76f);
            p.setShader(new LinearGradient(art.left, art.top, art.right, art.bottom,
                    darken(fc, 0.55f), darken(attrColor(attr), 0.35f), Shader.TileMode.CLAMP));
            cv.drawRect(art, p);
            p.setShader(null);
            boolean hasArt = artBitmap != null;
            if (hasArt) {
                // centre-crop to the (square) art window
                int bw = artBitmap.getWidth(), bh = artBitmap.getHeight();
                float want = art.width() / art.height();
                if ((float) bw / bh > want) {
                    int cw2 = Math.round(bh * want);
                    src.set((bw - cw2) / 2, 0, (bw + cw2) / 2, bh);
                } else {
                    int ch2 = Math.round(bw / want);
                    src.set(0, (bh - ch2) / 2, bw, (bh + ch2) / 2);
                }
                p.setFilterBitmap(true);
                cv.drawBitmap(artBitmap, src, art, p);
            }
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(dp * 1.5f);
            p.setColor(0x88000000);
            cv.drawRect(art, p);
            p.setStyle(Paint.Style.FILL);
            p.setTextAlign(Paint.Align.CENTER);
            if (!hasArt) {
                p.setColor(0x26FFFFFF);
                p.setTextSize(art.width() * 0.5f);
                cv.drawText(at.isEmpty() ? "" : at.substring(0, 1), art.centerX(), art.centerY() + art.width() * 0.18f, p);
                p.setColor(0xE6FFFFFF);
                String typeText = monster ? this.card.optString("typeText") : (frame == 7 ? "Spell" : "Trap");
                p.setTextSize(cw * 0.085f);
                cv.drawText(typeText, art.centerX(), art.bottom - cw * 0.06f, p);
            }

            // text box with stats
            RectF box = new RectF(card.left + m, art.bottom + cw * 0.05f, card.right - m, card.bottom - m);
            p.setColor(pend ? 0xFFDDEEE4 : 0xFFEDE3CC);
            cv.drawRoundRect(box, r / 2, r / 2, p);
            p.setColor(0xFF3A3020);
            p.setTextSize(cw * 0.055f);
            p.setTypeface(Typeface.DEFAULT);
            p.setTextAlign(Paint.Align.LEFT);
            String kind = monster ? "[" + this.card.optString("typeText") + this.card.optString("kindText") + "]"
                    : CompanionView.spellTrapLabel(this.card);
            drawFitted(cv, kind, box.left + cw * 0.03f, box.top + cw * 0.08f, box.width() - cw * 0.06f);
            if (!monster) {
                // first words of the effect, like the small print on a real card
                p.setTextSize(cw * 0.045f);
                p.setColor(0xFF5A5040);
                String d = this.card.optString("desc").replace('\n', ' ');
                float lineY = box.top + cw * 0.15f;
                int start = 0;
                while (start < d.length() && lineY < box.bottom - cw * 0.02f) {
                    int n = p.breakText(d, start, d.length(), true, box.width() - cw * 0.06f, null);
                    String part = d.substring(start, start + n);
                    boolean lastLine = lineY + cw * 0.058f >= box.bottom - cw * 0.02f;
                    if (lastLine && start + n < d.length()) part = part.substring(0, Math.max(0, part.length() - 1)) + "…";
                    cv.drawText(part, box.left + cw * 0.03f, lineY, p);
                    lineY += cw * 0.058f;
                    start += n;
                }
            }
            if (monster) {
                p.setTypeface(Typeface.DEFAULT_BOLD);
                p.setTextAlign(Paint.Align.RIGHT);
                p.setTextSize(cw * 0.07f);
                String s = "ATK/" + CompanionView.num(this.card.optInt("atk"))
                        + (CompanionView.isLink(this.card) ? "  LINK-" + this.card.optInt("link") : "  DEF/" + CompanionView.num(this.card.optInt("def")));
                cv.drawText(s, box.right - cw * 0.03f, box.bottom - cw * 0.04f, p);
            }
            p.setTypeface(Typeface.DEFAULT);
        }

        void drawFitted(Canvas cv, String s, float x, float y, float maxW) {
            float ts = p.getTextSize();
            while (p.measureText(s) > maxW && ts > 6 * dp) {
                ts *= 0.92f;
                p.setTextSize(ts);
            }
            cv.drawText(s, x, y, p);
        }

        static int darken(int c, float f) {
            return Color.rgb((int) (Color.red(c) * (1 - f)), (int) (Color.green(c) * (1 - f)), (int) (Color.blue(c) * (1 - f)));
        }

        static int lighten(int c, float f) {
            return Color.rgb((int) (Color.red(c) + (255 - Color.red(c)) * f), (int) (Color.green(c) + (255 - Color.green(c)) * f),
                    (int) (Color.blue(c) + (255 - Color.blue(c)) * f));
        }
    }
}
