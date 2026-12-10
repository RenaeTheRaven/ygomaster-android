package dev.renae.duelcompanion;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.view.View;

import org.json.JSONObject;

/** A card drawn from its data (frame colour, name bar, attribute, level, type, stats). */
class CardFace extends View {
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
            case 7: return CompanionView.SPELL_GREEN;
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
            case 8: return CompanionView.SPELL_GREEN;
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
                    new int[]{fc, fc, CompanionView.SPELL_GREEN, CompanionView.SPELL_GREEN}, new float[]{0, 0.5f, 0.5f, 1}, Shader.TileMode.CLAMP));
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
