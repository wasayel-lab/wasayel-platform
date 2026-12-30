package com.wasayel.app;

import android.content.Context;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.text.InputType;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;

final class Ui {
    static final int BG = Color.parseColor("#F2F6F4");
    static final int CARD = Color.parseColor("#FFFFFF");
    static final int PRIMARY = Color.parseColor("#0B3D2E");
    static final int ACCENT = Color.parseColor("#12A67A");
    static final int GOLD = Color.parseColor("#D9A441");
    static final int INK = Color.parseColor("#13251F");
    static final int MUTED = Color.parseColor("#65766F");
    static final int LINE = Color.parseColor("#DDE7E2");
    static final int SOFT = Color.parseColor("#E6F4EE");
    static final int DANGER = Color.parseColor("#B42318");
    static final int USER_BUBBLE = Color.parseColor("#0B3D2E");
    static final int SOFT_GOLD = Color.parseColor("#FBF3DF");

    private Ui() {}

    static int dp(Context c, float value) {
        return Math.round(TypedValue.applyDimension(
                TypedValue.COMPLEX_UNIT_DIP, value, c.getResources().getDisplayMetrics()));
    }

    static GradientDrawable round(int color, float radius, Context c) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadius(dp(c, radius));
        return d;
    }

    static GradientDrawable stroke(int fill, int strokeColor, float radius, Context c) {
        GradientDrawable d = round(fill, radius, c);
        d.setStroke(dp(c, 1), strokeColor);
        return d;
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
        return t;
    }

    static TextView heading(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(INK);
        t.setTextSize(17);
        t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        return t;
    }

    static TextView body(Context c, String text) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(INK);
        t.setTextSize(15);
        t.setLineSpacing(dp(c, 2), 1f);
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

    static EditText input(Context c, String hint, boolean multiline) {
        EditText e = new EditText(c);
        e.setHint(hint);
        e.setTextColor(INK);
        e.setHintTextColor(Color.parseColor("#95A59E"));
        e.setTextSize(15);
        e.setPadding(dp(c, 14), dp(c, 12), dp(c, 14), dp(c, 12));
        e.setBackground(stroke(CARD, LINE, 12, c));
        e.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                multiline ? ViewGroup.LayoutParams.WRAP_CONTENT : ViewGroup.LayoutParams.WRAP_CONTENT));
        if (multiline) {
            e.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE);
            e.setMinLines(2);
            e.setMaxLines(5);
            e.setGravity(Gravity.TOP | Gravity.START);
        } else {
            e.setSingleLine(true);
        }
        return e;
    }

    static Button button(Context c, String text, boolean primary) {
        Button b = new Button(c);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextSize(15);
        b.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        b.setTextColor(primary ? Color.WHITE : PRIMARY);
        b.setBackground(primary ? round(PRIMARY, 12, c) : stroke(CARD, LINE, 12, c));
        b.setPadding(dp(c, 16), dp(c, 10), dp(c, 16), dp(c, 10));
        b.setMinHeight(dp(c, 46));
        b.setStateListAnimator(null);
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
        b.setTextColor(primary ? Color.WHITE : PRIMARY);
        b.setBackground(primary ? round(ACCENT, 10, c) : stroke(CARD, LINE, 10, c));
        b.setPadding(dp(c, 12), dp(c, 6), dp(c, 12), dp(c, 6));
        b.setMinHeight(dp(c, 38));
        b.setMinimumWidth(0);
        b.setStateListAnimator(null);
        b.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return b;
    }

    static LinearLayout card(Context c) {
        LinearLayout l = column(c);
        l.setBackground(stroke(CARD, LINE, 16, c));
        l.setPadding(dp(c, 16), dp(c, 14), dp(c, 16), dp(c, 14));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(c, 12);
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

    static TextView chip(Context c, String text, int bg, int fg) {
        TextView t = new TextView(c);
        t.setText(text);
        t.setTextColor(fg);
        t.setTextSize(12);
        t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        t.setPadding(dp(c, 10), dp(c, 4), dp(c, 10), dp(c, 4));
        t.setBackground(round(bg, 20, c));
        return t;
    }

    static String orDash(String s) {
        return s == null || s.trim().isEmpty() ? "—" : s.trim();
    }
}
