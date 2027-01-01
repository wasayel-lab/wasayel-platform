package com.wasayel.app;

import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.text.InputType;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

final class Ui {
    static final int BG = Color.parseColor("#F8FAFC");
    static final int CARD = Color.parseColor("#FFFFFF");
    static final int PRIMARY = Color.parseColor("#198754");
    static final int PRIMARY_700 = Color.parseColor("#0F5132");
    static final int PRIMARY_50 = Color.parseColor("#ECFDF3");
    static final int PRIMARY_100 = Color.parseColor("#D1FAE5");
    static final int ACCENT = Color.parseColor("#E8833A");
    static final int INK = Color.parseColor("#0F172A");
    static final int INK_700 = Color.parseColor("#334155");
    static final int MUTED = Color.parseColor("#64748B");
    static final int FAINT = Color.parseColor("#475569");
    static final int LINE = Color.parseColor("#E2E8F0");
    static final int LINE_SOFT = Color.parseColor("#F1F5F9");
    static final int DANGER = Color.parseColor("#DC2626");
    static final int DANGER_TEXT = Color.parseColor("#B91C1C");
    static final int DANGER_BG = Color.parseColor("#FEE2E2");
    static final int SUCCESS = Color.parseColor("#16A34A");
    static final int SUCCESS_TEXT = Color.parseColor("#15803D");
    static final int SUCCESS_BG = Color.parseColor("#DCFCE7");
    static final int WARNING = Color.parseColor("#D97706");
    static final int WARNING_TEXT = Color.parseColor("#B45309");
    static final int WARNING_BG = Color.parseColor("#FEF3C7");
    static final int WARN_CARD = Color.parseColor("#FFFBEB");
    static final int WARN_LINE = Color.parseColor("#FDE68A");
    static final int SOFT_GOLD = WARN_CARD;
    static final int GOLD = WARN_LINE;
    static final int SOFT = PRIMARY_50;
    static final int USER_BUBBLE = PRIMARY_50;

    private Ui() {}

    static int dp(Context c, float value) {
        return Math.round(TypedValue.applyDimension(
                TypedValue.COMPLEX_UNIT_DIP, value, c.getResources().getDisplayMetrics()));
    }

    static int color(String raw, int fallback) {
        if (raw == null) return fallback;
        String value = raw.trim();
        if (!value.startsWith("#")) value = "#" + value;
        try {
            return Color.parseColor(value);
        } catch (Exception ignored) {
            return fallback;
        }
    }

    static GradientDrawable round(int color, float radius, Context c) {
        GradientDrawable d = new GradientDrawable();
        d.setShape(GradientDrawable.RECTANGLE);
        d.setColor(color);
        d.setCornerRadius(dp(c, radius));
        return d;
    }

    static GradientDrawable circle(int fill, int strokeColor, float strokeDp, Context c) {
        GradientDrawable d = new GradientDrawable();
        d.setShape(GradientDrawable.OVAL);
        d.setColor(fill);
        if (strokeDp > 0) d.setStroke(dp(c, strokeDp), strokeColor);
        return d;
    }

    static GradientDrawable stroke(int fill, int strokeColor, float radius, Context c) {
        return stroke(fill, strokeColor, radius, 1f, c);
    }

    static GradientDrawable stroke(int fill, int strokeColor, float radius, float strokeDp, Context c) {
        GradientDrawable d = round(fill, radius, c);
        d.setStroke(Math.max(1, dp(c, strokeDp)), strokeColor);
        return d;
    }

    static Drawable ripple(Drawable content, int rippleColor) {
        return new RippleDrawable(ColorStateList.valueOf(rippleColor), content, null);
    }

    static LinearLayout column(Context c) {
        LinearLayout l = new LinearLayout(c);
        l.setOrientation(LinearLayout.VERTICAL);
        l.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return l;
    }

    static LinearLayout row(Context c) {
        LinearLayout l = new LinearLayout(c);
        l.setOrientation(LinearLayout.HORIZONTAL);
        l.setGravity(Gravity.CENTER_VERTICAL);
        l.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return l;
    }

    static TextView title(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(INK);
        t.setTextSize(24);
        t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        t.setIncludeFontPadding(false);
        return t;
    }

    static TextView heading(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(INK);
        t.setTextSize(17);
        t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        t.setIncludeFontPadding(false);
        return t;
    }

    static TextView subheading(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(INK_700);
        t.setTextSize(15);
        t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        t.setIncludeFontPadding(false);
        return t;
    }

    static TextView body(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(INK);
        t.setTextSize(15);
        t.setLineSpacing(dp(c, 3), 1f);
        return t;
    }

    static TextView muted(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(MUTED);
        t.setTextSize(13);
        t.setLineSpacing(dp(c, 2), 1f);
        return t;
    }

    static TextView caption(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(MUTED);
        t.setTextSize(12);
        t.setLineSpacing(dp(c, 2), 1f);
        return t;
    }

    static TextView label(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(INK_700);
        t.setTextSize(13);
        t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        t.setIncludeFontPadding(false);
        return t;
    }

    static TextView eyebrow(Context c, String text, int color) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(color);
        t.setTextSize(12);
        t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        t.setIncludeFontPadding(false);
        return t;
    }

    static EditText input(Context c, String hint, boolean multiline) {
        EditText e = new EditText(c);
        e.setHint(hint);
        e.setTextColor(INK);
        e.setHintTextColor(Color.parseColor("#94A3B8"));
        e.setTextSize(15);
        e.setIncludeFontPadding(false);
        StateListDrawable bg = new StateListDrawable();
        bg.addState(new int[]{android.R.attr.state_focused}, stroke(CARD, PRIMARY, 12, 1.5f, c));
        bg.addState(new int[]{}, stroke(CARD, LINE, 12, 1f, c));
        e.setBackground(bg);
        if (multiline) {
            e.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE | InputType.TYPE_TEXT_FLAG_CAP_SENTENCES);
            e.setMinLines(2);
            e.setMaxLines(5);
            e.setGravity(Gravity.TOP | Gravity.START);
            e.setPadding(dp(c, 14), dp(c, 12), dp(c, 14), dp(c, 12));
            e.setMinHeight(dp(c, 88));
            e.setLineSpacing(dp(c, 3), 1f);
        } else {
            e.setSingleLine(true);
            e.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
            e.setPadding(dp(c, 14), 0, dp(c, 14), 0);
            e.setMinHeight(dp(c, 50));
        }
        e.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return e;
    }

    static EditText otpInput(Context c, String hint) {
        EditText e = input(c, hint, false);
        e.setInputType(InputType.TYPE_CLASS_NUMBER);
        e.setGravity(Gravity.CENTER);
        e.setTextSize(20);
        e.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        e.setLetterSpacing(0.25f);
        return e;
    }

    static Button button(Context c, String text, boolean primary) {
        Button b = new Button(c);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextSize(15);
        b.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        b.setTextColor(primary ? Color.WHITE : INK_700);
        int fill = primary ? PRIMARY : CARD;
        int border = primary ? PRIMARY : LINE;
        Drawable base = stroke(fill, border, 12, 1.2f, c);
        b.setBackground(ripple(base, primary ? 0x33FFFFFF : 0x140F172A));
        b.setPadding(dp(c, 18), dp(c, 12), dp(c, 18), dp(c, 12));
        b.setMinHeight(dp(c, 50));
        b.setMinimumHeight(dp(c, 50));
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setGravity(Gravity.CENTER);
        b.setStateListAnimator(null);
        b.setElevation(0);
        b.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return b;
    }

    static Button smallButton(Context c, String text, boolean primary) {
        Button b = new Button(c);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextSize(13);
        b.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        b.setTextColor(primary ? Color.WHITE : INK_700);
        int fill = primary ? PRIMARY : CARD;
        int border = primary ? PRIMARY : LINE;
        b.setBackground(ripple(stroke(fill, border, 10, 1f, c), primary ? 0x33FFFFFF : 0x140F172A));
        b.setPadding(dp(c, 14), dp(c, 8), dp(c, 14), dp(c, 8));
        b.setMinHeight(dp(c, 40));
        b.setMinimumHeight(dp(c, 40));
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setGravity(Gravity.CENTER);
        b.setStateListAnimator(null);
        b.setElevation(0);
        b.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return b;
    }

    static Button headerButton(Context c, String text) {
        Button b = new Button(c);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextSize(11);
        b.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        b.setTextColor(Color.WHITE);
        b.setBackground(ripple(stroke(0x22FFFFFF, 0x55FFFFFF, 10, 1f, c), 0x33FFFFFF));
        b.setPadding(dp(c, 10), 0, dp(c, 10), 0);
        b.setMinHeight(dp(c, 32));
        b.setMinimumHeight(dp(c, 32));
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setGravity(Gravity.CENTER);
        b.setStateListAnimator(null);
        b.setElevation(0);
        b.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return b;
    }

    static LinearLayout logoLockup(Context c, boolean white) {
        LinearLayout row = new LinearLayout(c);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
        int mark = dp(c, 36);
        ImageView icon = new ImageView(c);
        icon.setImageResource(white ? R.drawable.wasayel_mark_white : R.drawable.wasayel_mark_color);
        icon.setScaleType(ImageView.ScaleType.FIT_CENTER);
        LinearLayout.LayoutParams ilp = new LinearLayout.LayoutParams(mark, mark);
        ilp.setMarginEnd(dp(c, 4));
        icon.setLayoutParams(ilp);
        row.addView(icon);
        TextView word = new TextView(c);
        word.setText("وسايل");
        word.setTextColor(white ? Color.WHITE : PRIMARY_700);
        word.setTextSize(23);
        word.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        word.setIncludeFontPadding(false);
        row.addView(word);
        row.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return row;
    }

    static LinearLayout card(Context c) {
        LinearLayout l = column(c);
        l.setBackground(stroke(CARD, LINE, 16, 1f, c));
        l.setPadding(dp(c, 18), dp(c, 16), dp(c, 18), dp(c, 16));
        l.setElevation(dp(c, 1));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(c, 14);
        l.setLayoutParams(lp);
        return l;
    }

    static LinearLayout.LayoutParams margin(Context c, int left, int top, int right, int bottom) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.setMargins(dp(c, left), dp(c, top), dp(c, right), dp(c, bottom));
        return lp;
    }

    static View spacer(Context c, int height) {
        View v = new View(c);
        v.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, dp(c, height)));
        return v;
    }

    static View divider(Context c) {
        View v = new View(c);
        v.setBackgroundColor(LINE_SOFT);
        v.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, dp(c, 1)));
        return v;
    }

    static LinearLayout orDivider(Context c, String text) {
        LinearLayout row = new LinearLayout(c);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        row.setPadding(0, dp(c, 14), 0, dp(c, 14));
        View left = new View(c);
        left.setBackgroundColor(LINE);
        left.setLayoutParams(new LinearLayout.LayoutParams(0, dp(c, 1), 1f));
        row.addView(left);
        TextView label = caption(c, text);
        label.setPadding(dp(c, 12), 0, dp(c, 12), 0);
        row.addView(label);
        View right = new View(c);
        right.setBackgroundColor(LINE);
        right.setLayoutParams(new LinearLayout.LayoutParams(0, dp(c, 1), 1f));
        row.addView(right);
        return row;
    }

    static TextView chip(Context c, String text, int bg, int fg) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(fg);
        t.setTextSize(12);
        t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        t.setIncludeFontPadding(false);
        t.setPadding(dp(c, 10), dp(c, 5), dp(c, 10), dp(c, 5));
        t.setBackground(round(bg, 999, c));
        t.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return t;
    }

    static TextView chipPrimary(Context c, String text) {
        return chip(c, text, PRIMARY_50, PRIMARY_700);
    }

    static TextView chipSuccess(Context c, String text) {
        return chip(c, text, SUCCESS_BG, SUCCESS_TEXT);
    }

    static TextView chipWarning(Context c, String text) {
        return chip(c, text, WARNING_BG, WARNING_TEXT);
    }

    static TextView chipDanger(Context c, String text) {
        return chip(c, text, DANGER_BG, DANGER_TEXT);
    }

    static TextView chipNeutral(Context c, String text) {
        return chip(c, text, LINE_SOFT, INK_700);
    }

    static void weight(View v, float weight) {
        ViewGroup.LayoutParams raw = v.getLayoutParams();
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                0, raw != null ? raw.height : ViewGroup.LayoutParams.WRAP_CONTENT, weight);
        if (raw instanceof LinearLayout.LayoutParams) {
            LinearLayout.LayoutParams src = (LinearLayout.LayoutParams) raw;
            lp.setMargins(src.leftMargin, src.topMargin, src.rightMargin, src.bottomMargin);
        }
        v.setLayoutParams(lp);
    }

    static String orDash(String s) {
        return s == null || s.trim().isEmpty() ? "—" : s.trim();
    }
}
