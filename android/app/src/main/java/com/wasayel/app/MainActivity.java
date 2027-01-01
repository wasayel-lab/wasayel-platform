package com.wasayel.app;

import android.app.Activity;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.res.ColorStateList;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.Insets;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.InputType;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import androidx.annotation.NonNull;
import androidx.credentials.ClearCredentialStateRequest;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.exceptions.ClearCredentialException;
import androidx.credentials.exceptions.GetCredentialException;

import com.android.billingclient.api.AcknowledgePurchaseParams;
import com.android.billingclient.api.BillingClient;
import com.android.billingclient.api.BillingClientStateListener;
import com.android.billingclient.api.BillingFlowParams;
import com.android.billingclient.api.BillingResult;
import com.android.billingclient.api.PendingPurchasesParams;
import com.android.billingclient.api.ProductDetails;
import com.android.billingclient.api.Purchase;
import com.android.billingclient.api.PurchasesUpdatedListener;
import com.android.billingclient.api.QueryProductDetailsParams;
import com.android.billingclient.api.QueryPurchasesParams;
import com.google.android.libraries.identity.googleid.GetGoogleIdOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class MainActivity extends Activity implements PurchasesUpdatedListener {
    private static final int TAB_HOME = 0;
    private static final int TAB_AGENT = 1;
    private static final int TAB_STORES = 2;
    private static final int TAB_PLANS = 3;

    private ApiClient api;
    private SharedPreferences prefs;
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private final Handler main = new Handler(Looper.getMainLooper());

    private String token = "";
    private String playAccountId = "";
    private String googleClientId = "";
    private String googlePicture = "";
    private boolean passwordLoginEnabled = false;
    private JSONObject me;
    private JSONArray storesCache;
    private JSONArray plansCache;
    private int tab = TAB_HOME;
    private int sessionEpoch = 0;
    private FrameLayout contentBox;
    private final LinearLayout[] navItems = new LinearLayout[4];
    private final ImageView[] navIcons = new ImageView[4];
    private final TextView[] navLabels = new TextView[4];
    private int publicScreen = 0;
    private String lastLoginEmail = "";
    private boolean barLightStatus = true;
    private boolean barLightNav = true;

    private BillingClient billing;
    private boolean billingReady = false;
    private String pendingProductId;

    interface ApiCallback {
        void ok(JSONObject json);
        void error(String message);
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().getDecorView().setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        api = new ApiClient();
        prefs = getSharedPreferences("wasayel", MODE_PRIVATE);
        token = prefs.getString("token", "");
        playAccountId = prefs.getString("play_account_id", "");
        googlePicture = prefs.getString("picture_url", "");
        setupBilling();
        loadGoogleConfig();
        if (token.isEmpty()) showHome();
        else loadMe();
    }

    @Override
    protected void onResume() {
        super.onResume();
        if (!token.isEmpty() && prefs.getLong("last_play_check", 0) + 6 * 3600_000L < System.currentTimeMillis()) {
            refreshOwnedPurchases(false);
        }
    }

    private void setupBilling() {
        billing = BillingClient.newBuilder(this)
                .setListener(this)
                .enablePendingPurchases(PendingPurchasesParams.newBuilder().enableOneTimeProducts().build())
                .build();
        billing.startConnection(new BillingClientStateListener() {
            @Override
            public void onBillingSetupFinished(@NonNull BillingResult result) {
                billingReady = result.getResponseCode() == BillingClient.BillingResponseCode.OK;
            }

            @Override
            public void onBillingServiceDisconnected() {
                billingReady = false;
            }
        });
    }

    private void loadGoogleConfig() {
        apiCall(false, "/api/mobile/auth/google/config", null, new ApiCallback() {
            @Override
            public void ok(JSONObject json) {
                googleClientId = Json.str(json, "client_id");
                passwordLoginEnabled = Json.bool(json, false, "password_login");
            }

            @Override
            public void error(String message) {
                googleClientId = "";
                passwordLoginEnabled = false;
            }
        });
    }

    private void apiCall(boolean post, String path, JSONObject body, ApiCallback cb) {
        final String callToken = token;
        final int callEpoch = sessionEpoch;
        io.execute(() -> {
            try {
                JSONObject res = post ? api.post(path, body, callToken) : api.get(path, callToken);
                main.post(() -> {
                    if (callEpoch != sessionEpoch || !callToken.equals(token)) return;
                    cb.ok(res);
                });
            } catch (ApiClient.ApiException e) {
                String msg = e.getMessage();
                if (e.details != null) {
                    String reason = Json.str(e.details, "reason");
                    if ("google_not_configured".equals(reason)) msg = "دخول Google غير مهيأ على الخادم بعد";
                    else if ("google_invalid".equals(reason)) msg = "تعذّر التحقق من حساب Google، حاول مرة أخرى";
                    else if ("agent_disabled".equals(reason)) msg = "وكيل التصميم متوقف حالياً";
                    else if ("agent_not_configured".equals(reason)) msg = "مزوّد وكيل التصميم غير مهيأ";
                    else if ("channel_unavailable".equals(reason)) msg = "قناة التحقق غير متاحة حالياً، جرّب Google";
                    else if ("purchase_token_bound_elsewhere".equals(reason)) msg = "هذا الاشتراك مرتبط بحساب آخر";
                    else if ("google_play_not_configured".equals(reason)) msg = "الدفع عبر Google Play غير مهيأ على الخادم بعد";
                    else if ("purchase_inactive".equals(reason)) msg = "الاشتراك غير نشط بعد";
                    else if ("credentials_invalid".equals(reason)) msg = "البريد الإلكتروني أو كلمة المرور غير صحيحة";
                    else if ("credentials_required".equals(reason)) msg = "أدخل البريد الإلكتروني وكلمة المرور";
                    else if ("rate_limited".equals(reason)) msg = "محاولات كثيرة، انتظر قليلاً ثم حاول مرة أخرى";
                    else if ("password_login_unavailable".equals(reason)) msg = "الدخول بكلمة المرور غير مفعّل على الخادم";
                }
                String finalMsg = ErrorText.clean(msg, ErrorText.GENERIC);
                main.post(() -> {
                    if (callEpoch != sessionEpoch || !callToken.equals(token)) return;
                    cb.error(finalMsg);
                });
            } catch (Exception e) {
                main.post(() -> {
                    if (callEpoch != sessionEpoch || !callToken.equals(token)) return;
                    cb.error(ErrorText.NETWORK);
                });
            }
        });
    }

    private void toast(String msg) {
        Toast.makeText(this, msg, Toast.LENGTH_LONG).show();
    }

    // ─── شريط النظام والحواف ─────────────────────────────────────────

    private void styleSystemBars(boolean lightStatus, boolean lightNav) {
        barLightStatus = lightStatus;
        barLightNav = lightNav;
        applyBarStyle();
    }

    private void applyBarStyle() {
        Window w = getWindow();
        View decor = w.getDecorView();
        int legacy = View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION;
        if (barLightStatus) legacy |= View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR;
        if (barLightNav && Build.VERSION.SDK_INT >= 26) legacy |= View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR;
        decor.setSystemUiVisibility(legacy);
        if (Build.VERSION.SDK_INT >= 30) {
            w.setDecorFitsSystemWindows(false);
            WindowInsetsController ctrl = w.getInsetsController();
            if (ctrl != null) {
                int mask = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS
                        | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
                int appearance = 0;
                if (barLightStatus) appearance |= WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS;
                if (barLightNav) appearance |= WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
                ctrl.setSystemBarsAppearance(appearance, mask);
            }
        }
        w.setStatusBarColor(Color.TRANSPARENT);
        w.setNavigationBarColor(Color.TRANSPARENT);
        if (Build.VERSION.SDK_INT >= 29) w.setNavigationBarContrastEnforced(false);
    }

    @Override
    public void onContentChanged() {
        super.onContentChanged();
        applyBarStyle();
    }

    private int[] readInsets(WindowInsets in) {
        int top;
        int bottom;
        int ime = 0;
        if (Build.VERSION.SDK_INT >= 30) {
            Insets bars = in.getInsets(WindowInsets.Type.systemBars());
            top = bars.top;
            bottom = bars.bottom;
            Insets keyboard = in.getInsets(WindowInsets.Type.ime());
            ime = keyboard.bottom;
        } else {
            top = in.getSystemWindowInsetTop();
            bottom = in.getSystemWindowInsetBottom();
            if (bottom > Ui.dp(this, 120)) ime = bottom;
        }
        return new int[]{top, bottom, ime};
    }

    private void applyScrollInsets(final ScrollView sv) {
        sv.setOnApplyWindowInsetsListener((v, insets) -> {
            int[] d = readInsets(insets);
            v.setPadding(0, d[0], 0, Math.max(d[1], d[2]));
            return insets;
        });
        sv.requestApplyInsets();
    }

    private void applyRootInsets(final View root) {
        root.setOnApplyWindowInsetsListener((v, insets) -> {
            int[] d = readInsets(insets);
            v.setPadding(0, d[0], 0, Math.max(d[1], d[2]));
            return insets;
        });
        root.requestApplyInsets();
    }

    private void applyShellInsets(final LinearLayout root, final LinearLayout header, final LinearLayout bottomWrap) {
        root.setOnApplyWindowInsetsListener((v, insets) -> {
            int[] d = readInsets(insets);
            header.setPadding(Ui.dp(this, 16), Ui.dp(this, 10) + d[0], Ui.dp(this, 16), Ui.dp(this, 10));
            int navPad = d[2] > 0 ? 0 : d[1];
            bottomWrap.setPadding(0, 0, 0, navPad);
            v.setPadding(0, 0, 0, d[2]);
            return insets;
        });
        root.requestApplyInsets();
    }

    // ─── الدخول ───────────────────────────────────────────────────────

    private View scrollPage(LinearLayout inner) {
        ScrollView sv = new ScrollView(this);
        sv.setBackgroundColor(Ui.BG);
        sv.setFillViewport(true);
        sv.addView(inner);
        applyScrollInsets(sv);
        return sv;
    }

    private View googleButton(String text, Runnable onClick) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.HORIZONTAL);
        box.setGravity(Gravity.CENTER);
        box.setClickable(true);
        box.setFocusable(true);
        box.setBackground(Ui.ripple(Ui.stroke(Ui.CARD, Ui.LINE, 12, 1.2f, this), 0x140F172A));
        box.setPadding(Ui.dp(this, 16), Ui.dp(this, 13), Ui.dp(this, 16), Ui.dp(this, 13));
        box.setMinimumHeight(Ui.dp(this, 52));
        box.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        TextView mark = new TextView(this);
        mark.setText("G");
        mark.setTextColor(Ui.PRIMARY_700);
        mark.setTextSize(13);
        mark.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        mark.setGravity(Gravity.CENTER);
        mark.setIncludeFontPadding(false);
        mark.setBackground(Ui.circle(Ui.PRIMARY_50, 0, 0, this));
        LinearLayout.LayoutParams mlp = new LinearLayout.LayoutParams(Ui.dp(this, 24), Ui.dp(this, 24));
        mlp.setMarginEnd(Ui.dp(this, 10));
        mark.setLayoutParams(mlp);
        box.addView(mark);

        TextView label = new TextView(this);
        label.setText(text);
        label.setTextColor(Ui.INK);
        label.setTextSize(15);
        label.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        label.setIncludeFontPadding(false);
        box.addView(label);
        box.setOnClickListener(v -> onClick.run());
        return box;
    }

    private TextView footerLink(String text, String url) {
        TextView link = new TextView(this);
        link.setText(text);
        link.setTextColor(Ui.MUTED);
        link.setTextSize(12);
        link.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        link.setGravity(Gravity.CENTER);
        link.setPadding(Ui.dp(this, 10), Ui.dp(this, 6), Ui.dp(this, 10), Ui.dp(this, 6));
        link.setBackground(Ui.ripple(Ui.round(0x00000000, 999, this), 0x140F172A));
        link.setOnClickListener(v -> openUrl(url));
        return link;
    }

    private void showHome() {
        publicScreen = 0;
        styleSystemBars(true, true);
        LinearLayout root = Ui.column(this);
        root.setPadding(Ui.dp(this, 20), Ui.dp(this, 24), Ui.dp(this, 20), Ui.dp(this, 28));

        LinearLayout top = Ui.row(this);
        top.addView(Ui.logoLockup(this, false));
        View topGap = new View(this);
        topGap.setLayoutParams(new LinearLayout.LayoutParams(0, 1, 1f));
        top.addView(topGap);
        Button login = Ui.smallButton(this, "دخول", false);
        login.setOnClickListener(v -> showLogin());
        top.addView(login);
        root.addView(top);
        root.addView(Ui.spacer(this, 20));

        LinearLayout hero = new LinearLayout(this);
        hero.setOrientation(LinearLayout.VERTICAL);
        hero.setBackground(Ui.round(Ui.PRIMARY_700, 22, this));
        hero.setElevation(Ui.dp(this, 3));
        hero.setPadding(Ui.dp(this, 20), Ui.dp(this, 22), Ui.dp(this, 20), Ui.dp(this, 22));
        hero.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        hero.addView(Ui.chip(this, "متاجر إلكترونية متعددة البائعين",
                0x22FFFFFF, Color.WHITE));
        hero.addView(Ui.spacer(this, 14));
        TextView heroTitle = Ui.title(this, "ابنِ متجرك متعدد البائعين في دقائق");
        heroTitle.setTextColor(Color.WHITE);
        heroTitle.setTextSize(26);
        heroTitle.setLineSpacing(Ui.dp(this, 4), 1f);
        hero.addView(heroTitle);
        hero.addView(Ui.spacer(this, 10));
        TextView heroBody = Ui.body(this,
                "تحدّث مع وكيل وسايل بجملة واحدة، وسيجمع التفاصيل المطلوبة ثم يبني متجرك " +
                "وأقسامه وبائعيه وإعداداته — ولا ينفذ أي خطوة قبل موافقتك.");
        heroBody.setTextColor(Color.parseColor("#D9F2E4"));
        heroBody.setTextSize(14);
        heroBody.setLineSpacing(Ui.dp(this, 3), 1f);
        hero.addView(heroBody);
        hero.addView(Ui.spacer(this, 18));
        Button cta = Ui.button(this, "ابدأ متجرك مجاناً", true);
        cta.setBackground(Ui.ripple(Ui.round(Color.WHITE, 12, this), 0x33000000));
        cta.setTextColor(Ui.PRIMARY_700);
        cta.setOnClickListener(v -> showLogin());
        hero.addView(cta);
        hero.addView(Ui.spacer(this, 12));
        TextView heroNote = Ui.caption(this, "تجربة مجانية 3 أيام · اشتراك واضح لا عمولة");
        heroNote.setTextColor(Color.parseColor("#D9F2E4"));
        heroNote.setGravity(Gravity.CENTER);
        hero.addView(heroNote);
        root.addView(hero);
        root.addView(Ui.spacer(this, 24));

        TextView featuresTitle = Ui.heading(this, "لماذا وسايل؟");
        featuresTitle.setTextSize(18);
        root.addView(featuresTitle);
        root.addView(Ui.spacer(this, 12));
        root.addView(landingCard("وكيل يبني متجرك",
                "أخبره بفكرة متجرك وسيجمع التفاصيل بسرعة ثم ينشئ المتجر ويجهّز أقسامه وبائعينه."));
        root.addView(landingCard("متعدد البائعين جاهز للإنتاج",
                "أساس حقيقي للأسواق متعددة البائعين: أدوار، مدن، أقسام، منتجات، إعدادات ومتاجر فرعية."));
        root.addView(landingCard("اشتراك لا عمولة",
                "ادفع اشتراكاً واضحاً بدل اقتطاع عمولة من كل عملية بيع."));

        root.addView(Ui.spacer(this, 6));
        TextView stepsTitle = Ui.heading(this, "كيف تبدأ؟");
        stepsTitle.setTextSize(18);
        root.addView(stepsTitle);
        root.addView(Ui.spacer(this, 12));
        root.addView(landingStep("1", "أخبر الوكيل بفكرتك", "اسم المتجر، نوع البيع، والمدينة إن أردت — والباقي نستنتجه بسرعة."));
        root.addView(landingStep("2", "راجع ووافق", "كل إجراء يقترحه الوكيل يظهر لك للموافقة قبل تنفيذه."));
        root.addView(landingStep("3", "متجرك جاهز", "تفتح متجرك وتديره من التطبيق، وتعدّله يدوياً من استوديو الويب."));

        addAuthFooter(root);
        setContentView(scrollPage(root));
    }

    private View landingCard(String title, String body) {
        LinearLayout card = Ui.card(this);
        card.setPadding(Ui.dp(this, 16), Ui.dp(this, 14), Ui.dp(this, 16), Ui.dp(this, 14));
        TextView h = Ui.heading(this, title);
        h.setTextSize(16);
        card.addView(h);
        card.addView(Ui.spacer(this, 6));
        TextView b = Ui.body(this, body);
        b.setTextSize(13);
        b.setTextColor(Ui.INK_700);
        b.setLineSpacing(Ui.dp(this, 2), 1f);
        card.addView(b);
        return card;
    }

    private View landingStep(String badgeText, String title, String body) {
        LinearLayout card = Ui.card(this);
        card.setPadding(Ui.dp(this, 16), Ui.dp(this, 14), Ui.dp(this, 16), Ui.dp(this, 14));
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.TOP);
        row.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        TextView badge = new TextView(this);
        badge.setText(badgeText);
        badge.setTextColor(Ui.PRIMARY_700);
        badge.setTextSize(14);
        badge.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        badge.setIncludeFontPadding(false);
        badge.setGravity(Gravity.CENTER);
        badge.setBackground(Ui.circle(Ui.PRIMARY_50, Ui.PRIMARY_100, 1f, this));
        LinearLayout.LayoutParams blp = new LinearLayout.LayoutParams(Ui.dp(this, 30), Ui.dp(this, 30));
        blp.setMarginEnd(Ui.dp(this, 12));
        badge.setLayoutParams(blp);
        row.addView(badge);
        LinearLayout col = Ui.column(this);
        Ui.weight(col, 1f);
        TextView h = Ui.heading(this, title);
        h.setTextSize(15);
        col.addView(h);
        col.addView(Ui.spacer(this, 4));
        TextView b = Ui.body(this, body);
        b.setTextSize(13);
        b.setTextColor(Ui.INK_700);
        b.setLineSpacing(Ui.dp(this, 2), 1f);
        col.addView(b);
        row.addView(col);
        card.addView(row);
        return card;
    }

    private void addAuthFooter(LinearLayout root) {
        TextView termsNote = Ui.caption(this, "بالمتابعة توافق على شروط الاستخدام وسياسة الخصوصية.");
        termsNote.setGravity(Gravity.CENTER);
        termsNote.setPadding(0, Ui.dp(this, 18), 0, Ui.dp(this, 4));
        root.addView(termsNote);

        LinearLayout links = new LinearLayout(this);
        links.setOrientation(LinearLayout.HORIZONTAL);
        links.setGravity(Gravity.CENTER);
        links.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        links.addView(footerLink("الشروط", "https://wasayel.com/terms"));
        links.addView(footerLink("الخصوصية", "https://wasayel.com/privacy"));
        links.addView(footerLink("التواصل", "https://wasayel.com/contact"));
        root.addView(links);
    }

    private LinearLayout authRoot(String title, String sub) {
        styleSystemBars(true, true);
        LinearLayout root = Ui.column(this);
        root.setGravity(Gravity.CENTER_HORIZONTAL);
        root.setPadding(Ui.dp(this, 20), Ui.dp(this, 34), Ui.dp(this, 20), Ui.dp(this, 28));
        root.addView(Ui.logoLockup(this, false));

        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(Ui.stroke(Ui.CARD, Ui.LINE, 20, 1f, this));
        card.setElevation(Ui.dp(this, 4));
        card.setPadding(Ui.dp(this, 22), Ui.dp(this, 24), Ui.dp(this, 22), Ui.dp(this, 24));
        LinearLayout.LayoutParams cardLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        cardLp.topMargin = Ui.dp(this, 22);
        card.setLayoutParams(cardLp);

        TextView titleView = Ui.title(this, title);
        titleView.setTextSize(24);
        titleView.setGravity(Gravity.CENTER);
        titleView.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        card.addView(titleView);
        TextView subView = Ui.muted(this, sub);
        subView.setTextSize(14);
        subView.setGravity(Gravity.CENTER);
        subView.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        subView.setPadding(0, Ui.dp(this, 8), 0, Ui.dp(this, 20));
        card.addView(subView);

        root.addView(card);
        root.setTag(card);
        addAuthFooter(root);
        return root;
    }

    private void showLogin() {
        showLoginStep1(lastLoginEmail);
    }

    private void showLoginStep1(String prefill) {
        publicScreen = 1;
        if (prefill != null) lastLoginEmail = prefill;
        LinearLayout root = authRoot("تسجيل الدخول",
                "ادخل بحساب Google أو أدخل بريدك الإلكتروني وسنرسل إليك رمز التحقق.");
        LinearLayout card = (LinearLayout) root.getTag();

        card.addView(googleButton("المتابعة عبر Google", this::startGoogleSignIn));
        card.addView(Ui.orDivider(this, "أو"));
        card.addView(Ui.label(this, "البريد الإلكتروني"));
        card.addView(Ui.spacer(this, 6));
        EditText email = Ui.input(this, "name@example.com", false);
        email.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
        email.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
        email.setText(lastLoginEmail);
        card.addView(email);
        card.addView(Ui.spacer(this, 14));
        Button next = Ui.button(this, "متابعة", true);
        card.addView(next);
        next.setOnClickListener(v -> {
            String address = email.getText().toString().trim();
            if (address.isEmpty() || !address.contains("@") || !address.contains(".")) {
                toast("أدخل بريداً إلكترونياً صحيحاً");
                return;
            }
            lastLoginEmail = address;
            JSONObject body = new JSONObject();
            try {
                body.put("channel", "email");
                body.put("subject", address);
            } catch (Exception ignored) {}
            next.setEnabled(false);
            next.setAlpha(0.55f);
            next.setText("جارٍ إرسال الرمز...");
            apiCall(true, "/api/mobile/auth/send", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    toast("أرسلنا رمز التحقق إلى بريدك.");
                    showLoginStep2(address);
                }
                @Override public void error(String message) {
                    next.setEnabled(true);
                    next.setAlpha(1f);
                    next.setText("متابعة");
                    toast(message);
                }
            });
        });

        if (passwordLoginEnabled) {
            TextView review = new TextView(this);
            review.setText("دخول المراجعة بكلمة المرور");
            review.setTextColor(Ui.MUTED);
            review.setTextSize(12);
            review.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
            review.setGravity(Gravity.CENTER);
            review.setPadding(0, Ui.dp(this, 16), 0, Ui.dp(this, 4));
            review.setBackground(Ui.ripple(Ui.round(0x00000000, 999, this), 0x140F172A));
            review.setOnClickListener(v -> showPasswordLogin());
            card.addView(review);
        }

        TextView back = new TextView(this);
        back.setText("العودة إلى الرئيسية");
        back.setTextColor(Ui.MUTED);
        back.setTextSize(12);
        back.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        back.setGravity(Gravity.CENTER);
        back.setPadding(Ui.dp(this, 10), Ui.dp(this, 12), Ui.dp(this, 10), Ui.dp(this, 6));
        back.setBackground(Ui.ripple(Ui.round(0x00000000, 999, this), 0x140F172A));
        back.setOnClickListener(v -> showHome());
        root.addView(back, Math.max(0, root.getChildCount() - 2));
        setContentView(scrollPage(root));
    }

    private void showLoginStep2(String address) {
        publicScreen = 2;
        lastLoginEmail = address;
        LinearLayout root = authRoot("تحقق من بريدك",
                "أدخل رمز التحقق المكوّن من 6 أرقام المرسل إلى\n" + address);
        LinearLayout card = (LinearLayout) root.getTag();

        card.addView(Ui.label(this, "رمز التحقق"));
        card.addView(Ui.spacer(this, 6));
        EditText code = Ui.otpInput(this, "······");
        card.addView(code);
        card.addView(Ui.spacer(this, 14));
        Button verify = Ui.button(this, "تحقق ودخول", true);
        card.addView(verify);
        card.addView(Ui.spacer(this, 10));
        Button resend = Ui.button(this, "إعادة إرسال الرمز", false);
        card.addView(resend);

        verify.setOnClickListener(v -> {
            String c = code.getText().toString().trim();
            if (c.isEmpty()) { toast("أدخل رمز التحقق"); return; }
            JSONObject body = new JSONObject();
            try {
                body.put("channel", "email");
                body.put("subject", address);
                body.put("code", c);
            } catch (Exception ignored) {}
            verify.setEnabled(false);
            verify.setAlpha(0.55f);
            verify.setText("جارٍ التحقق...");
            apiCall(true, "/api/mobile/auth/verify", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    acceptAuth(json);
                }
                @Override public void error(String message) {
                    verify.setEnabled(true);
                    verify.setAlpha(1f);
                    verify.setText("تحقق ودخول");
                    toast(message);
                }
            });
        });

        resend.setOnClickListener(v -> {
            JSONObject body = new JSONObject();
            try {
                body.put("channel", "email");
                body.put("subject", address);
            } catch (Exception ignored) {}
            resend.setEnabled(false);
            resend.setAlpha(0.55f);
            resend.setText("جارٍ إرسال الرمز...");
            apiCall(true, "/api/mobile/auth/send", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    resend.setEnabled(true);
                    resend.setAlpha(1f);
                    resend.setText("إعادة إرسال الرمز");
                    toast("أرسلنا رمزاً جديداً إلى بريدك.");
                }
                @Override public void error(String message) {
                    resend.setEnabled(true);
                    resend.setAlpha(1f);
                    resend.setText("إعادة إرسال الرمز");
                    toast(message);
                }
            });
        });

        TextView change = new TextView(this);
        change.setText("تغيير البريد الإلكتروني");
        change.setTextColor(Ui.PRIMARY_700);
        change.setTextSize(13);
        change.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        change.setGravity(Gravity.CENTER);
        change.setPadding(Ui.dp(this, 10), Ui.dp(this, 14), Ui.dp(this, 10), Ui.dp(this, 6));
        change.setBackground(Ui.ripple(Ui.round(0x00000000, 999, this), 0x140F172A));
        change.setOnClickListener(v -> showLoginStep1(address));
        card.addView(change);
        setContentView(scrollPage(root));
    }

    private void showPasswordLogin() {
        if (!passwordLoginEnabled) {
            toast("الدخول بكلمة المرور غير مفعّل على الخادم");
            showLogin();
            return;
        }
        publicScreen = 3;
        LinearLayout root = authRoot("دخول المراجعة",
                "لحسابات مراجعة Google Play. أدخل البريد الإلكتروني وكلمة المرور.");
        LinearLayout card = (LinearLayout) root.getTag();

        card.addView(Ui.label(this, "البريد الإلكتروني"));
        card.addView(Ui.spacer(this, 6));
        EditText email = Ui.input(this, "name@example.com", false);
        email.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
        email.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
        email.setText(lastLoginEmail);
        card.addView(email);
        card.addView(Ui.spacer(this, 12));
        card.addView(Ui.label(this, "كلمة المرور"));
        card.addView(Ui.spacer(this, 6));
        EditText password = Ui.input(this, "••••••••", false);
        password.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD);
        card.addView(password);
        card.addView(Ui.spacer(this, 14));
        Button login = Ui.button(this, "دخول", true);
        card.addView(login);
        login.setOnClickListener(v -> {
            String e = email.getText().toString().trim();
            String p = password.getText().toString();
            if (e.isEmpty() || p.isEmpty()) { toast("أدخل البريد الإلكتروني وكلمة المرور"); return; }
            JSONObject body = new JSONObject();
            try {
                body.put("email", e);
                body.put("password", p);
            } catch (Exception ignored) {}
            login.setEnabled(false);
            login.setAlpha(0.55f);
            apiCall(true, "/api/mobile/auth/password", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    acceptAuth(json);
                }
                @Override public void error(String message) {
                    login.setEnabled(true);
                    login.setAlpha(1f);
                    toast(message);
                }
            });
        });

        TextView back = new TextView(this);
        back.setText("العودة لتسجيل الدخول");
        back.setTextColor(Ui.MUTED);
        back.setTextSize(12);
        back.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        back.setGravity(Gravity.CENTER);
        back.setPadding(Ui.dp(this, 10), Ui.dp(this, 12), Ui.dp(this, 10), Ui.dp(this, 6));
        back.setBackground(Ui.ripple(Ui.round(0x00000000, 999, this), 0x140F172A));
        back.setOnClickListener(v -> showLoginStep1(lastLoginEmail));
        root.addView(back, Math.max(0, root.getChildCount() - 2));
        setContentView(scrollPage(root));
    }

    private void startGoogleSignIn() {
        if (googleClientId == null || googleClientId.isEmpty()) {
            toast("دخول Google غير مهيأ بعد. استخدم رمز التحقق أو تحقق من إعداد الخادم.");
            return;
        }
        try {
            GetGoogleIdOption option = new GetGoogleIdOption.Builder()
                    .setFilterByAuthorizedAccounts(false)
                    .setServerClientId(googleClientId)
                    .setAutoSelectEnabled(false)
                    .build();
            GetCredentialRequest request = new GetCredentialRequest.Builder()
                    .addCredentialOption(option)
                    .build();
            CredentialManager manager = CredentialManager.create(this);
            manager.getCredentialAsync(this, request, null, main::post,
                    new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
                        @Override
                        public void onResult(GetCredentialResponse response) {
                            try {
                                GoogleIdTokenCredential cred = GoogleIdTokenCredential.createFrom(
                                        response.getCredential().getData());
                                String idToken = cred.getIdToken();
                                String picture = cred.getProfilePictureUri() != null
                                        ? cred.getProfilePictureUri().toString() : "";
                                signInWithGoogle(idToken, picture, cred.getDisplayName());
                            } catch (Exception e) {
                                toast("تعذّر قراءة حساب Google، حاول مرة أخرى");
                            }
                        }

                        @Override
                        public void onError(@NonNull GetCredentialException e) {
                            toast("لم يكتمل الدخول عبر Google");
                        }
                    });
        } catch (Exception e) {
            toast("تعذّر بدء الدخول عبر Google على هذا الجهاز");
        }
    }

    private void signInWithGoogle(String idToken, String picture, String displayName) {
        JSONObject body = new JSONObject();
        try { body.put("id_token", idToken); } catch (Exception ignored) {}
        apiCall(true, "/api/mobile/auth/google", body, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                if (picture != null && !picture.isEmpty() && Json.str(json, "picture_url").isEmpty()) {
                    try { json.put("picture_url", picture); } catch (Exception ignored) {}
                }
                String returnedName = Json.str(json, "full_name");
                boolean defaultName = returnedName.isEmpty() || "صاحِب المَشروع".equals(returnedName);
                if (displayName != null && !displayName.trim().isEmpty() && defaultName) {
                    try { json.put("full_name", displayName.trim()); } catch (Exception ignored) {}
                }
                acceptAuth(json);
            }
            @Override public void error(String message) { toast(message); }
        });
    }

    private void acceptAuth(JSONObject json) {
        sessionEpoch++;
        me = null;
        storesCache = null;
        plansCache = null;
        pendingProductId = null;
        token = Json.str(json, "token");
        playAccountId = Json.str(json, "play_account_id");
        googlePicture = Json.str(json, "picture_url");
        prefs.edit()
                .putString("token", token)
                .putString("play_account_id", playAccountId)
                .putString("picture_url", googlePicture)
                .putString("full_name", Json.str(json, "full_name"))
                .remove("verified_purchase_token")
                .remove("last_play_check")
                .apply();
        if (Json.bool(json, true, "consented")) {
            loadMe();
        } else {
            showConsent();
        }
    }

    private void showConsent() {
        styleSystemBars(true, true);
        LinearLayout root = Ui.column(this);
        root.setGravity(Gravity.CENTER_HORIZONTAL);
        root.setPadding(Ui.dp(this, 20), Ui.dp(this, 34), Ui.dp(this, 20), Ui.dp(this, 28));
        root.addView(Ui.logoLockup(this, false));

        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(Ui.stroke(Ui.CARD, Ui.LINE, 20, 1f, this));
        card.setElevation(Ui.dp(this, 4));
        card.setPadding(Ui.dp(this, 22), Ui.dp(this, 24), Ui.dp(this, 22), Ui.dp(this, 24));
        LinearLayout.LayoutParams cardLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        cardLp.topMargin = Ui.dp(this, 22);
        card.setLayoutParams(cardLp);

        TextView title = Ui.title(this, "قبل أن نبدأ");
        title.setGravity(Gravity.CENTER);
        title.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        card.addView(title);
        card.addView(Ui.spacer(this, 12));
        TextView body = Ui.body(this,
                "بالمتابعة توافق على شروط الاستخدام وسياسة الخصوصية لمنصة وسايل، " +
                "وتفويض الوكيل في إنشاء متجرك وإدارة إعداداته وفق طلباتك. " +
                "يمكنك مراجعة الشروط والسياسة في أي وقت من صفحات المنصة.");
        body.setTextSize(14);
        body.setTextColor(Ui.INK_700);
        card.addView(body);
        card.addView(Ui.spacer(this, 14));

        LinearLayout links = new LinearLayout(this);
        links.setOrientation(LinearLayout.HORIZONTAL);
        links.setGravity(Gravity.CENTER);
        links.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        Button terms = Ui.smallButton(this, "شروط الاستخدام", false);
        terms.setOnClickListener(v -> openUrl("https://wasayel.com/terms"));
        Button privacy = Ui.smallButton(this, "سياسة الخصوصية", false);
        privacy.setOnClickListener(v -> openUrl("https://wasayel.com/privacy"));
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        terms.setLayoutParams(tlp);
        LinearLayout.LayoutParams plp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        plp.setMarginStart(Ui.dp(this, 8));
        privacy.setLayoutParams(plp);
        links.addView(terms);
        links.addView(privacy);
        card.addView(links);
        card.addView(Ui.spacer(this, 18));

        CheckBox agree = new CheckBox(this);
        agree.setText("أوافق على الشروط وسياسة الخصوصية");
        agree.setTextColor(Ui.INK);
        agree.setTextSize(14);
        agree.setButtonTintList(ColorStateList.valueOf(Ui.PRIMARY));
        agree.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        agree.setPadding(Ui.dp(this, 2), Ui.dp(this, 4), Ui.dp(this, 2), Ui.dp(this, 4));
        card.addView(agree);
        card.addView(Ui.spacer(this, 14));

        Button accept = Ui.button(this, "متابعة", true);
        card.addView(accept);
        accept.setOnClickListener(v -> {
            if (!agree.isChecked()) { toast("يرجى الموافقة على الشروط أولاً"); return; }
            JSONObject payload = new JSONObject();
            try { payload.put("accepted", true); } catch (Exception ignored) {}
            accept.setEnabled(false);
            accept.setAlpha(0.55f);
            apiCall(true, "/api/mobile/consent/accept", payload, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    accept.setEnabled(true);
                    accept.setAlpha(1f);
                    loadMe();
                }
                @Override public void error(String message) {
                    accept.setEnabled(true);
                    accept.setAlpha(1f);
                    toast(message);
                }
            });
        });
        root.addView(card);
        setContentView(scrollPage(root));
    }

    private void openUrl(String url) {
        Intent i = new Intent(this, PreviewActivity.class);
        i.putExtra("url", url);
        i.putExtra("title", "وسايل");
        startActivity(i);
    }

    // ─── الهيكل الرئيسي ───────────────────────────────────────────────

    private void loadMe() {
        showLoading("جارٍ تحميل حسابك...");
        apiCall(false, "/api/mobile/me", null, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                me = json;
                playAccountId = Json.str(json, "play_account_id");
                String pic = Json.str(json, "picture_url");
                if (!pic.isEmpty()) googlePicture = pic;
                String serverName = Json.str(json, "full_name");
                String savedName = prefs.getString("full_name", "");
                boolean serverDefault = serverName.isEmpty() || "صاحِب المَشروع".equals(serverName);
                String nameToSave = serverDefault && !savedName.isEmpty() ? savedName : serverName;
                prefs.edit()
                        .putString("play_account_id", playAccountId)
                        .putString("picture_url", googlePicture)
                        .putString("full_name", nameToSave)
                        .apply();
                if (!Json.bool(json, true, "consented")) {
                    showConsent();
                    return;
                }
                storesCache = Json.arr(json, "stores");
                showShell();
            }
            @Override public void error(String message) {
                if (message.contains("التصريح") || message.toLowerCase().contains("auth")) {
                    clearSessionAndLogin();
                } else {
                    showRetry(message, MainActivity.this::loadMe);
                }
            }
        });
    }

    private void clearSessionAndLogin() {
        sessionEpoch++;
        token = "";
        me = null;
        playAccountId = "";
        googlePicture = "";
        storesCache = null;
        plansCache = null;
        pendingProductId = null;
        contentBox = null;
        tab = TAB_HOME;
        for (int i = 0; i < navItems.length; i++) {
            navItems[i] = null;
            navIcons[i] = null;
            navLabels[i] = null;
        }
        prefs.edit()
                .remove("token")
                .remove("play_account_id")
                .remove("picture_url")
                .remove("full_name")
                .remove("verified_purchase_token")
                .remove("last_play_check")
                .apply();
        try {
            CredentialManager manager = CredentialManager.create(this);
            manager.clearCredentialStateAsync(new ClearCredentialStateRequest(), null, Runnable::run,
                    new CredentialManagerCallback<Void, ClearCredentialException>() {
                        @Override public void onResult(Void ignored) {}
                        @Override public void onError(@NonNull ClearCredentialException e) {}
                    });
        } catch (Exception ignored) {}
        showLogin();
    }

    private void showLoading(String message) {
        styleSystemBars(true, true);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setGravity(Gravity.CENTER);
        root.setBackgroundColor(Ui.BG);
        ProgressBar pb = new ProgressBar(this);
        pb.setIndeterminate(true);
        pb.setIndeterminateTintList(ColorStateList.valueOf(Ui.PRIMARY));
        pb.setLayoutParams(new LinearLayout.LayoutParams(Ui.dp(this, 34), Ui.dp(this, 34)));
        root.addView(pb);
        root.addView(Ui.spacer(this, 14));
        TextView t = Ui.body(this, message);
        t.setTextColor(Ui.MUTED);
        t.setTextSize(14);
        root.addView(t);
        applyRootInsets(root);
        setContentView(root);
    }

    private void showRetry(String message, Runnable retry) {
        message = ErrorText.clean(message, ErrorText.GENERIC);
        styleSystemBars(true, true);
        LinearLayout root = Ui.column(this);
        root.setGravity(Gravity.CENTER);
        root.setBackgroundColor(Ui.BG);
        root.setPadding(Ui.dp(this, 24), Ui.dp(this, 24), Ui.dp(this, 24), Ui.dp(this, 24));
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(Ui.stroke(Ui.CARD, Ui.LINE, 20, 1f, this));
        card.setElevation(Ui.dp(this, 2));
        card.setPadding(Ui.dp(this, 22), Ui.dp(this, 22), Ui.dp(this, 22), Ui.dp(this, 22));
        card.setGravity(Gravity.CENTER_HORIZONTAL);
        TextView heading = Ui.heading(this, "تعذّر الاتصال");
        heading.setTextSize(18);
        card.addView(heading);
        card.addView(Ui.spacer(this, 8));
        TextView t = Ui.muted(this, message);
        t.setGravity(Gravity.CENTER);
        card.addView(t);
        card.addView(Ui.spacer(this, 16));
        Button b = Ui.button(this, "إعادة المحاولة", true);
        b.setOnClickListener(v -> retry.run());
        card.addView(b);
        root.addView(card);
        applyRootInsets(root);
        setContentView(root);
    }

    private View buildAvatar(String name, String pictureUrl, int sizeDp) {
        int size = Ui.dp(this, sizeDp);
        FrameLayout box = new FrameLayout(this);
        GradientDrawable bg = Ui.circle(Ui.PRIMARY, 0x44FFFFFF, 1.2f, this);
        box.setBackground(bg);
        LinearLayout.LayoutParams boxLp = new LinearLayout.LayoutParams(size, size);
        box.setLayoutParams(boxLp);

        ImageView image = new ImageView(this);
        image.setScaleType(ImageView.ScaleType.CENTER_CROP);
        image.setVisibility(View.GONE);
        box.addView(image, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        String initial = name == null ? "" : name.trim();
        if (initial.isEmpty()) initial = "و";
        else initial = initial.substring(0, 1);
        TextView letter = new TextView(this);
        letter.setText(initial);
        letter.setTextColor(Color.WHITE);
        letter.setTextSize(sizeDp <= 38 ? 14 : 18);
        letter.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        letter.setIncludeFontPadding(false);
        letter.setGravity(Gravity.CENTER);
        box.addView(letter, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        if (pictureUrl != null && (pictureUrl.startsWith("https://") || pictureUrl.startsWith("http://"))) {
            final String url = pictureUrl;
            io.execute(() -> {
                Bitmap bitmap = null;
                HttpURLConnection conn = null;
                try {
                    conn = (HttpURLConnection) new URL(url).openConnection();
                    conn.setConnectTimeout(8000);
                    conn.setReadTimeout(8000);
                    conn.setInstanceFollowRedirects(true);
                    if (conn.getResponseCode() == 200) {
                        try (InputStream in = conn.getInputStream()) {
                            bitmap = BitmapFactory.decodeStream(in);
                        }
                    }
                } catch (Exception ignored) {
                } finally {
                    if (conn != null) conn.disconnect();
                }
                if (bitmap != null) {
                    final Bitmap loaded = bitmap;
                    main.post(() -> {
                        image.setImageBitmap(loaded);
                        image.setVisibility(View.VISIBLE);
                        letter.setVisibility(View.GONE);
                    });
                }
            });
        }
        return box;
    }

    private void showShell() {
        styleSystemBars(false, true);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(Ui.BG);

        String fullName = me != null ? Json.str(me, "full_name") : "";
        if (fullName.isEmpty() || "صاحِب المَشروع".equals(fullName))
            fullName = prefs.getString("full_name", fullName);
        String picture = me != null ? Json.str(me, "picture_url") : "";
        if (picture.isEmpty()) picture = googlePicture;

        LinearLayout header = Ui.row(this);
        header.setBackgroundColor(Ui.PRIMARY_700);
        header.setPadding(Ui.dp(this, 16), Ui.dp(this, 10), Ui.dp(this, 16), Ui.dp(this, 10));
        header.addView(Ui.logoLockup(this, true));

        View headerGap = new View(this);
        headerGap.setLayoutParams(new LinearLayout.LayoutParams(0, 1, 1f));
        header.addView(headerGap);

        LinearLayout userCol = Ui.column(this);
        userCol.setGravity(Gravity.END);
        userCol.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        TextView userName = new TextView(this);
        userName.setText(fullName.isEmpty() ? "حسابك" : fullName);
        userName.setTextColor(Color.WHITE);
        userName.setTextSize(13);
        userName.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        userName.setIncludeFontPadding(false);
        userName.setMaxLines(1);
        userName.setEllipsize(android.text.TextUtils.TruncateAt.END);
        userName.setGravity(Gravity.END);
        userCol.addView(userName);
        TextView tier = new TextView(this);
        tier.setText(planLine());
        tier.setTextColor(Color.parseColor("#C9E3D6"));
        tier.setTextSize(11);
        tier.setIncludeFontPadding(false);
        tier.setMaxLines(1);
        tier.setEllipsize(android.text.TextUtils.TruncateAt.END);
        tier.setGravity(Gravity.END);
        tier.setPadding(0, Ui.dp(this, 2), 0, 0);
        userCol.addView(tier);
        LinearLayout.LayoutParams userLp = (LinearLayout.LayoutParams) userCol.getLayoutParams();
        userLp.setMarginEnd(Ui.dp(this, 8));
        userCol.setLayoutParams(userLp);
        header.addView(userCol);

        View avatar = buildAvatar(fullName, picture, 36);
        LinearLayout.LayoutParams avLp = new LinearLayout.LayoutParams(Ui.dp(this, 36), Ui.dp(this, 36));
        avLp.setMarginEnd(Ui.dp(this, 8));
        avatar.setLayoutParams(avLp);
        header.addView(avatar);

        Button account = Ui.headerButton(this, "تبديل");
        account.setContentDescription("تبديل الحساب");
        account.setOnClickListener(v -> clearSessionAndLogin());
        header.addView(account);
        root.addView(header);

        contentBox = new FrameLayout(this);
        LinearLayout.LayoutParams contentLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f);
        contentBox.setLayoutParams(contentLp);
        root.addView(contentBox);

        LinearLayout bottomWrap = Ui.column(this);
        bottomWrap.setBackgroundColor(Color.WHITE);
        bottomWrap.setElevation(Ui.dp(this, 8));
        View topLine = new View(this);
        topLine.setBackgroundColor(Ui.LINE);
        bottomWrap.addView(topLine, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, Ui.dp(this, 1)));

        LinearLayout nav = new LinearLayout(this);
        nav.setOrientation(LinearLayout.HORIZONTAL);
        nav.setGravity(Gravity.CENTER_VERTICAL);
        nav.setPadding(Ui.dp(this, 8), Ui.dp(this, 8), Ui.dp(this, 8), Ui.dp(this, 8));
        nav.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        String[] labels = {"الرئيسية", "الوكيل", "متاجري", "الباقات"};
        int[] iconRes = {R.drawable.ic_tab_home, R.drawable.ic_tab_agent, R.drawable.ic_tab_stores, R.drawable.ic_tab_plans};
        for (int i = 0; i < 4; i++) {
            final int idx = i;
            LinearLayout item = new LinearLayout(this);
            item.setOrientation(LinearLayout.VERTICAL);
            item.setGravity(Gravity.CENTER);
            item.setPadding(Ui.dp(this, 6), Ui.dp(this, 6), Ui.dp(this, 6), Ui.dp(this, 6));
            item.setClickable(true);
            item.setFocusable(true);
            item.setBackground(Ui.ripple(Ui.round(0x00000000, 12, this), 0x140F172A));
            item.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
            ImageView icon = new ImageView(this);
            icon.setImageResource(iconRes[i]);
            icon.setScaleType(ImageView.ScaleType.CENTER_INSIDE);
            icon.setColorFilter(Ui.MUTED);
            icon.setLayoutParams(new LinearLayout.LayoutParams(Ui.dp(this, 22), Ui.dp(this, 22)));
            item.addView(icon);
            TextView label = new TextView(this);
            label.setText(labels[i]);
            label.setTextSize(11);
            label.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
            label.setTextColor(Ui.MUTED);
            label.setIncludeFontPadding(false);
            LinearLayout.LayoutParams llp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            llp.topMargin = Ui.dp(this, 3);
            label.setLayoutParams(llp);
            item.addView(label);
            item.setOnClickListener(v -> selectTab(idx));
            navItems[i] = item;
            navIcons[i] = icon;
            navLabels[i] = label;
            nav.addView(item);
        }
        bottomWrap.addView(nav);
        root.addView(bottomWrap);

        applyShellInsets(root, header, bottomWrap);
        setContentView(root);
        selectTab(TAB_HOME);
    }

    private boolean inTrial() {
        return me != null && Json.bool(me, false, "in_trial");
    }

    private long trialDaysLeft() {
        return me == null ? 0 : Json.num(me, 0, "trial_days_left");
    }

    private String planLine() {
        if (me == null) return "";
        if (inTrial()) {
            long days = trialDaysLeft();
            return days > 0 ? "تجربة مجانية · " + days + " أيام متبقية" : "تجربة مجانية · تنتهي اليوم";
        }
        String label = Json.str(me, "plan_label");
        long price = Json.num(me, 0, "price_sar");
        return label.isEmpty() ? "وسايل" : (label + (price > 0 ? " · " + price + " ر.س/شهر" : " · مجاني"));
    }

    private void selectTab(int index) {
        tab = index;
        for (int i = 0; i < 4; i++) {
            boolean active = i == index;
            if (navItems[i] == null) continue;
            navItems[i].setBackground(active
                    ? Ui.round(Ui.PRIMARY_50, 12, this)
                    : Ui.ripple(Ui.round(0x00000000, 12, this), 0x140F172A));
            navIcons[i].setColorFilter(active ? Ui.PRIMARY_700 : Ui.MUTED);
            navLabels[i].setTextColor(active ? Ui.PRIMARY_700 : Ui.MUTED);
        }
        if (index == TAB_HOME) showHomeTab();
        else if (index == TAB_AGENT) showAgent();
        else if (index == TAB_STORES) showStores();
        else showPlans();
    }

    private void setContent(View view) {
        contentBox.removeAllViews();
        contentBox.addView(view, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
    }

    private ScrollView paddedContent(LinearLayout inner) {
        ScrollView sv = new ScrollView(this);
        sv.setBackgroundColor(Ui.BG);
        sv.setFillViewport(true);
        inner.setPadding(Ui.dp(this, 16), Ui.dp(this, 16), Ui.dp(this, 16), Ui.dp(this, 24));
        sv.addView(inner);
        return sv;
    }

    // ─── الرئيسية ─────────────────────────────────────────────────────

    private void showHomeTab() {
        LinearLayout root = Ui.column(this);
        root.addView(Ui.eyebrow(this, "الرئيسية", Ui.PRIMARY_700));
        root.addView(Ui.spacer(this, 5));
        root.addView(Ui.title(this, "مرحباً بك في وسايل"));
        TextView sub = Ui.muted(this,
                "من هنا تبدأ: افتح صفحة الوكيل المستقلة لبناء متجرك، أو راجع متاجرك وباقتك.");
        sub.setPadding(0, Ui.dp(this, 6), 0, 0);
        root.addView(sub);
        root.addView(Ui.spacer(this, 14));

        boolean trial = inTrial();
        LinearLayout status = new LinearLayout(this);
        status.setOrientation(LinearLayout.VERTICAL);
        status.setBackground(Ui.stroke(trial ? Ui.WARN_CARD : Ui.PRIMARY_50,
                trial ? Ui.WARN_LINE : Ui.PRIMARY_100, 16, 1.2f, this));
        status.setPadding(Ui.dp(this, 16), Ui.dp(this, 14), Ui.dp(this, 16), Ui.dp(this, 14));
        LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        slp.bottomMargin = Ui.dp(this, 14);
        status.setLayoutParams(slp);

        status.addView(Ui.eyebrow(this, trial ? "باقتك الحالية" : "اشتراكك", trial ? Ui.WARNING_TEXT : Ui.PRIMARY_700));
        status.addView(Ui.spacer(this, 6));
        String planLabel = me != null ? Json.str(me, "plan_label") : "";
        TextView planTitle = Ui.heading(this,
                planLabel.isEmpty() ? (trial ? "الباقة التجريبية المجانية" : "وسايل") : planLabel);
        planTitle.setTextSize(18);
        planTitle.setTextColor(trial ? Ui.WARNING_TEXT : Ui.PRIMARY_700);
        status.addView(planTitle);
        if (trial) {
            status.addView(Ui.spacer(this, 6));
            long days = trialDaysLeft();
            status.addView(Ui.body(this, days > 0
                    ? "تجربة مجانية لمدة 3 أيام · متبقٍ " + days + " أيام تقريباً"
                    : "تجربة مجانية لمدة 3 أيام · تنتهي اليوم"));
        }
        long used = me != null ? Json.num(me, 0, "stores_used") : 0;
        long limit = me != null ? Json.num(me, 0, "stores_limit") : 0;
        status.addView(Ui.spacer(this, 8));
        status.addView(Ui.caption(this,
                "المتاجر المستخدمة: " + used + (limit > 0 ? " من " + limit : "")));
        root.addView(status);

        LinearLayout ctaCard = Ui.card(this);
        ctaCard.setBackground(Ui.stroke(Ui.CARD, Ui.LINE, 16, 1f, this));
        ctaCard.addView(Ui.eyebrow(this, "وكيل التصميم", Ui.PRIMARY_700));
        ctaCard.addView(Ui.spacer(this, 6));
        TextView ctaTitle = Ui.heading(this, "أنشئ متجرك بالتحدث إلى الوكيل");
        ctaTitle.setTextSize(19);
        ctaCard.addView(ctaTitle);
        ctaCard.addView(Ui.spacer(this, 8));
        TextView ctaBody = Ui.body(this,
                "أخبر الوكيل بفكرة متجرك متعدد البائعين، وسيجمع ما يحتاجه سريعاً ثم ينشئ المتجر بعد موافقتك.");
        ctaBody.setTextSize(14);
        ctaBody.setTextColor(Ui.INK_700);
        ctaCard.addView(ctaBody);
        ctaCard.addView(Ui.spacer(this, 14));
        Button openAgent = Ui.button(this, "افتح الدردشة مع الوكيل", true);
        openAgent.setOnClickListener(v -> selectTab(TAB_AGENT));
        ctaCard.addView(openAgent);
        root.addView(ctaCard);

        TextView stepsTitle = Ui.heading(this, "مسار سريع");
        stepsTitle.setTextSize(17);
        root.addView(stepsTitle);
        root.addView(Ui.spacer(this, 10));
        root.addView(landingStep("1", "صف متجرك للوكيل", "جملة واحدة تكفي: النوع، النشاط، والمدينة إن أردت."));
        root.addView(landingStep("2", "وافق على الإجراءات", "تراجع كل خطوة قبل تنفيذها من الوكيل."));
        root.addView(landingStep("3", "تابع متجرك", "افتح متاجرك للمعاينة، أو راجع الباقات والاشتراك."));

        LinearLayout quick = Ui.row(this);
        Button stores = Ui.smallButton(this, "متاجري", false);
        stores.setOnClickListener(v -> selectTab(TAB_STORES));
        Button plans = Ui.smallButton(this, "الباقات", false);
        LinearLayout.LayoutParams plp = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        plp.setMarginStart(Ui.dp(this, 8));
        plans.setLayoutParams(plp);
        LinearLayout.LayoutParams stlp = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        stores.setLayoutParams(stlp);
        plans.setOnClickListener(v -> selectTab(TAB_PLANS));
        quick.addView(stores);
        quick.addView(plans);
        root.addView(quick);

        setContent(paddedContent(root));
    }

    // ─── الوكيل ───────────────────────────────────────────────────────

    private void showAgent() {
        showContentLoading("جارٍ فتح الوكيل...");
        apiCall(false, "/api/mobile/agent/session", null, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                boolean available = Json.bool(json, true, "available");
                String reason = Json.str(json, "reason");
                JSONObject session = Json.obj(json, "session", "Session");
                renderAgent(available, reason, session);
            }
            @Override public void error(String message) {
                setContent(retryContent(message, MainActivity.this::showAgent));
            }
        });
    }

    private void showContentLoading(String message) {
        if (contentBox == null) return;
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        l.setGravity(Gravity.CENTER);
        l.setBackgroundColor(Ui.BG);
        ProgressBar pb = new ProgressBar(this);
        pb.setIndeterminate(true);
        pb.setIndeterminateTintList(ColorStateList.valueOf(Ui.PRIMARY));
        pb.setLayoutParams(new LinearLayout.LayoutParams(Ui.dp(this, 30), Ui.dp(this, 30)));
        l.addView(pb);
        l.addView(Ui.spacer(this, 12));
        TextView t = Ui.body(this, message);
        t.setTextColor(Ui.MUTED);
        t.setTextSize(14);
        l.addView(t);
        setContent(l);
    }

    private View retryContent(String message, Runnable retry) {
        message = ErrorText.clean(message, ErrorText.GENERIC);
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        l.setGravity(Gravity.CENTER);
        l.setPadding(Ui.dp(this, 24), Ui.dp(this, 24), Ui.dp(this, 24), Ui.dp(this, 24));
        l.setBackgroundColor(Ui.BG);
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(Ui.stroke(Ui.CARD, Ui.LINE, 20, 1f, this));
        card.setElevation(Ui.dp(this, 2));
        card.setPadding(Ui.dp(this, 22), Ui.dp(this, 22), Ui.dp(this, 22), Ui.dp(this, 22));
        card.setGravity(Gravity.CENTER_HORIZONTAL);
        TextView heading = Ui.heading(this, "تعذّر التحميل");
        heading.setTextSize(17);
        card.addView(heading);
        card.addView(Ui.spacer(this, 8));
        TextView t = Ui.muted(this, message);
        t.setGravity(Gravity.CENTER);
        card.addView(t);
        card.addView(Ui.spacer(this, 14));
        Button b = Ui.button(this, "إعادة المحاولة", true);
        b.setOnClickListener(v -> retry.run());
        card.addView(b);
        l.addView(card);
        return l;
    }

    private void renderAgent(boolean available, String reason, JSONObject session) {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(Ui.BG);
        root.setLayoutParams(new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        LinearLayout head = Ui.row(this);
        head.setGravity(Gravity.TOP);
        head.setPadding(Ui.dp(this, 16), Ui.dp(this, 12), Ui.dp(this, 16), Ui.dp(this, 8));
        LinearLayout headCol = Ui.column(this);
        Ui.weight(headCol, 1f);
        headCol.addView(Ui.eyebrow(this, "دردشة الوكيل", Ui.PRIMARY_700));
        headCol.addView(Ui.spacer(this, 4));
        headCol.addView(Ui.title(this, "وكيل وسايل"));
        TextView sub = Ui.muted(this,
                "صف متجرك وسأبني الإجراءات ثم أنفذها بعد موافقتك.");
        sub.setTextSize(13);
        sub.setPadding(0, Ui.dp(this, 4), 0, 0);
        headCol.addView(sub);
        head.addView(headCol);

        Button reset = Ui.smallButton(this, "محادثة جديدة", false);
        LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        rlp.setMarginStart(Ui.dp(this, 8));
        reset.setLayoutParams(rlp);
        reset.setOnClickListener(v -> rootResetAgent());
        head.addView(reset);
        root.addView(head);

        View headLine = new View(this);
        headLine.setBackgroundColor(Ui.LINE);
        root.addView(headLine, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, Ui.dp(this, 1)));

        ScrollView messagesScroll = new ScrollView(this);
        messagesScroll.setFillViewport(true);
        messagesScroll.setClipToPadding(false);
        LinearLayout messages = Ui.column(this);
        messages.setPadding(Ui.dp(this, 16), Ui.dp(this, 12), Ui.dp(this, 16), Ui.dp(this, 16));
        messagesScroll.addView(messages);
        LinearLayout.LayoutParams mlp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f);
        root.addView(messagesScroll, mlp);

        EditText input = Ui.input(this,
                "اكتب طلبك للوكيل... مثال: أنشئ متجراً إلكترونياً متعدد البائعين باسم متجر الريادة", true);

        if (!available) {
            LinearLayout notice = new LinearLayout(this);
            notice.setOrientation(LinearLayout.VERTICAL);
            notice.setBackground(Ui.stroke(Ui.WARN_CARD, Ui.WARN_LINE, 16, 1f, this));
            notice.setPadding(Ui.dp(this, 18), Ui.dp(this, 16), Ui.dp(this, 18), Ui.dp(this, 16));
            LinearLayout.LayoutParams nlp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            nlp.bottomMargin = Ui.dp(this, 14);
            notice.setLayoutParams(nlp);
            TextView nh = Ui.heading(this, "الوكيل غير متاح حالياً");
            nh.setTextColor(Ui.WARNING_TEXT);
            notice.addView(nh);
            notice.addView(Ui.spacer(this, 6));
            notice.addView(Ui.body(this, reasonText(reason)));
            messages.addView(notice);
        } else {
            JSONArray turns = Json.arr(session, "Turns", "turns");
            if (turns == null || turns.length() == 0) {
                LinearLayout welcome = new LinearLayout(this);
                welcome.setOrientation(LinearLayout.VERTICAL);
                welcome.setBackground(Ui.stroke(Ui.PRIMARY_50, Ui.PRIMARY_100, 16, 1f, this));
                welcome.setPadding(Ui.dp(this, 18), Ui.dp(this, 18), Ui.dp(this, 18), Ui.dp(this, 18));
                LinearLayout.LayoutParams wlp = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                wlp.bottomMargin = Ui.dp(this, 14);
                welcome.setLayoutParams(wlp);

                TextView wh = Ui.heading(this, "ابدأ بوصف متجرك");
                wh.setTextColor(Ui.PRIMARY_700);
                welcome.addView(wh);
                welcome.addView(Ui.spacer(this, 8));
                TextView ex = Ui.body(this,
                        "مثال: «أنشئ متجراً متعدد البائعين لبيع المنتجات الإلكترونية في أبها باسم متجر الريادة، بهوية خضراء».\n\n" +
                        "سأقترح خطة وأدوات قابلة للتطبيق، ولن يُنفَّذ أي تغيير إلا بعد موافقتك.");
                ex.setTextSize(14);
                ex.setTextColor(Ui.INK_700);
                welcome.addView(ex);
                welcome.addView(Ui.spacer(this, 12));

                HorizontalScrollView hsv = new HorizontalScrollView(this);
                hsv.setHorizontalScrollBarEnabled(false);
                hsv.setLayoutParams(new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
                LinearLayout chipsRow = new LinearLayout(this);
                chipsRow.setOrientation(LinearLayout.HORIZONTAL);
                chipsRow.setLayoutParams(new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
                String[] suggestions = {"متجر إلكترونيات متعدد البائعين", "متجر أزياء وعبايات", "سوق خدمات منزلية"};
                for (int i = 0; i < suggestions.length; i++) {
                    final String suggestion = suggestions[i];
                    TextView chip = new TextView(this);
                    chip.setText(suggestion);
                    chip.setTextColor(Ui.INK_700);
                    chip.setTextSize(12);
                    chip.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
                    chip.setPadding(Ui.dp(this, 12), Ui.dp(this, 8), Ui.dp(this, 12), Ui.dp(this, 8));
                    chip.setBackground(Ui.ripple(Ui.stroke(Ui.CARD, Ui.LINE, 999, 1f, this), 0x140F172A));
                    chip.setClickable(true);
                    LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(
                            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                    if (i < suggestions.length - 1) clp.setMarginEnd(Ui.dp(this, 8));
                    chip.setLayoutParams(clp);
                    chip.setOnClickListener(v -> {
                        input.setText(suggestion);
                        input.requestFocus();
                        input.setSelection(input.getText().length());
                    });
                    chipsRow.addView(chip);
                }
                hsv.addView(chipsRow);
                welcome.addView(hsv);
                messages.addView(welcome);
            } else {
                for (int i = 0; i < turns.length(); i++) {
                    JSONObject turn = turns.optJSONObject(i);
                    if (turn == null) continue;
                    messages.addView(buildTurn(turn, available));
                }
            }
        }

        View composerLine = new View(this);
        composerLine.setBackgroundColor(Ui.LINE);
        root.addView(composerLine, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, Ui.dp(this, 1)));

        LinearLayout composer = Ui.column(this);
        composer.setBackgroundColor(Ui.CARD);
        composer.setElevation(Ui.dp(this, 8));
        composer.setPadding(Ui.dp(this, 16), Ui.dp(this, 10), Ui.dp(this, 16), Ui.dp(this, 10));
        composer.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        composer.addView(Ui.label(this, "رسالتك إلى الوكيل"));
        composer.addView(Ui.spacer(this, 6));
        composer.addView(input);
        composer.addView(Ui.spacer(this, 8));
        Button send = Ui.button(this, "إرسال إلى الوكيل", true);
        send.setEnabled(available);
        if (!available) send.setAlpha(0.55f);
        composer.addView(send);
        TextView note = Ui.caption(this, "لن يُطبَّق أي إجراء قبل موافقتك.");
        note.setGravity(Gravity.CENTER);
        note.setPadding(0, Ui.dp(this, 5), 0, 0);
        composer.addView(note);
        root.addView(composer);

        send.setOnClickListener(v -> {
            String text = input.getText().toString().trim();
            if (text.isEmpty()) { toast("اكتب رسالتك أولاً"); return; }
            JSONObject body = new JSONObject();
            try { body.put("message", text); } catch (Exception ignored) {}
            send.setEnabled(false);
            send.setAlpha(0.55f);
            send.setText("الوكيل يعمل...");
            input.setEnabled(false);
            apiCall(true, "/api/mobile/agent/send", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    input.setText("");
                    JSONObject next = Json.obj(json, "session", "Session");
                    renderAgent(Json.bool(json, true, "available"), "", next);
                }
                @Override public void error(String message) {
                    send.setEnabled(true);
                    send.setAlpha(1f);
                    send.setText("إرسال إلى الوكيل");
                    input.setEnabled(true);
                    toast(message);
                }
            });
        });

        setContent(root);
        messagesScroll.post(() -> messagesScroll.fullScroll(View.FOCUS_DOWN));
    }

    private void rootResetAgent() {
        JSONObject body = new JSONObject();
        apiCall(true, "/api/mobile/agent/reset", body, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                renderAgent(true, "", Json.obj(json, "session", "Session"));
            }
            @Override public void error(String message) { toast(message); }
        });
    }

    private String reasonText(String reason) {
        if ("agent_disabled".equals(reason)) return "تم إيقاف وكيل التصميم مؤقتاً من لوحة المنصة.";
        if ("agent_not_configured".equals(reason)) return "مزوّد الوكيل غير مهيأ في الخادم.";
        return "تحقق من إعدادات المنصة أو حاول لاحقاً.";
    }

    private View buildTurn(JSONObject turn, boolean available) {
        String role = Json.str(turn, "Role", "role");
        String text = Json.str(turn, "Text", "text");
        JSONObject tool = Json.obj(turn, "Tool", "tool");
        boolean user = "user".equalsIgnoreCase(role);
        if (!user) text = ErrorText.cleanAssistant(text);
        LinearLayout wrapper = Ui.column(this);
        wrapper.setLayoutParams(Ui.margin(this, 0, 0, 0, 14));
        int maxBubble = (int) (getResources().getDisplayMetrics().widthPixels * 0.78f);

        if (user) {
            LinearLayout row = new LinearLayout(this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            row.setGravity(Gravity.END);
            row.setLayoutParams(new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
            if (!text.isEmpty()) {
                TextView bubble = new TextView(this);
                bubble.setText(text);
                bubble.setTextSize(15);
                bubble.setLineSpacing(Ui.dp(this, 3), 1f);
                bubble.setTextColor(Ui.INK);
                bubble.setPadding(Ui.dp(this, 14), Ui.dp(this, 11), Ui.dp(this, 14), Ui.dp(this, 11));
                bubble.setBackground(Ui.stroke(Ui.PRIMARY_50, Ui.PRIMARY_100, 16, 1f, this));
                bubble.setMaxWidth(maxBubble);
                row.addView(bubble);
            }
            wrapper.addView(row);
            if (tool != null) wrapper.addView(buildToolCard(tool, available));
            return wrapper;
        }

        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.TOP);
        row.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        TextView avatar = new TextView(this);
        avatar.setText("و");
        avatar.setTextColor(Ui.PRIMARY_700);
        avatar.setTextSize(12);
        avatar.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        avatar.setIncludeFontPadding(false);
        avatar.setGravity(Gravity.CENTER);
        avatar.setBackground(Ui.circle(Ui.PRIMARY_50, Ui.PRIMARY_100, 1f, this));
        LinearLayout.LayoutParams al = new LinearLayout.LayoutParams(Ui.dp(this, 30), Ui.dp(this, 30));
        al.setMarginEnd(Ui.dp(this, 8));
        avatar.setLayoutParams(al);
        row.addView(avatar);

        LinearLayout bodyCol = Ui.column(this);
        Ui.weight(bodyCol, 1f);
        if (!text.isEmpty()) {
            TextView bubble = new TextView(this);
            bubble.setText(text);
            bubble.setTextSize(15);
            bubble.setLineSpacing(Ui.dp(this, 3), 1f);
            bubble.setTextColor(Ui.INK);
            bubble.setPadding(Ui.dp(this, 14), Ui.dp(this, 11), Ui.dp(this, 14), Ui.dp(this, 11));
            bubble.setBackground(Ui.stroke(Ui.CARD, Ui.LINE, 16, 1f, this));
            bubble.setElevation(Ui.dp(this, 1));
            bubble.setLayoutParams(new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));
            bodyCol.addView(bubble);
        }
        if (tool != null) bodyCol.addView(buildToolCard(tool, available));
        row.addView(bodyCol);
        wrapper.addView(row);
        return wrapper;
    }

    private View buildToolCard(JSONObject tool, boolean available) {
        String id = Json.str(tool, "Id", "id");
        String name = Json.str(tool, "Name", "name");
        String status = Json.str(tool, "Status", "status");
        String result = ErrorText.clean(Json.str(tool, "Result", "result"), ErrorText.TOOL_FAILED);
        String input = Json.str(tool, "InputJson", "input_json");

        int bg;
        int border;
        int chipBg;
        int chipFg;
        if ("pending".equalsIgnoreCase(status)) {
            bg = Ui.WARN_CARD;
            border = Ui.WARN_LINE;
            chipBg = Ui.WARNING_BG;
            chipFg = Ui.WARNING_TEXT;
        } else if ("applied".equalsIgnoreCase(status)) {
            bg = Color.parseColor("#F0FDF4");
            border = Color.parseColor("#BBF7D0");
            chipBg = Ui.SUCCESS_BG;
            chipFg = Ui.SUCCESS_TEXT;
        } else if ("error".equalsIgnoreCase(status)) {
            bg = Color.parseColor("#FEF2F2");
            border = Color.parseColor("#FECACA");
            chipBg = Ui.DANGER_BG;
            chipFg = Ui.DANGER_TEXT;
        } else if ("rejected".equalsIgnoreCase(status)) {
            bg = Ui.BG;
            border = Ui.LINE;
            chipBg = Ui.LINE_SOFT;
            chipFg = Ui.MUTED;
        } else {
            bg = Ui.WARN_CARD;
            border = Ui.WARN_LINE;
            chipBg = Ui.WARNING_BG;
            chipFg = Ui.WARNING_TEXT;
        }

        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(Ui.stroke(bg, border, 14, 1f, this));
        card.setPadding(Ui.dp(this, 14), Ui.dp(this, 12), Ui.dp(this, 14), Ui.dp(this, 12));
        LinearLayout.LayoutParams cl = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        cl.topMargin = Ui.dp(this, 8);
        card.setLayoutParams(cl);

        LinearLayout top = Ui.row(this);
        top.setGravity(Gravity.TOP);
        LinearLayout titleCol = Ui.column(this);
        Ui.weight(titleCol, 1f);
        TextView eyebrow = Ui.caption(this, "إجراء مقترح");
        eyebrow.setTextSize(11);
        titleCol.addView(eyebrow);
        TextView title = Ui.heading(this, toolLabel(name));
        title.setTextSize(15);
        titleCol.addView(title);
        top.addView(titleCol);
        TextView chip = Ui.chip(this, statusLabel(status), chipBg, chipFg);
        LinearLayout.LayoutParams chlp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        chlp.setMarginStart(Ui.dp(this, 8));
        chip.setLayoutParams(chlp);
        top.addView(chip);
        card.addView(top);

        if (!input.isEmpty() && !"{}".equals(input)) {
            TextView in = new TextView(this);
            in.setText(shorten(input, 280));
            in.setTextSize(11);
            in.setTypeface(Typeface.MONOSPACE);
            in.setTextColor(Ui.INK_700);
            in.setLineSpacing(Ui.dp(this, 2), 1f);
            in.setPadding(Ui.dp(this, 10), Ui.dp(this, 8), Ui.dp(this, 10), Ui.dp(this, 8));
            in.setBackground(Ui.stroke(Ui.CARD, Ui.LINE, 8, 1f, this));
            LinearLayout.LayoutParams ilp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            ilp.topMargin = Ui.dp(this, 10);
            in.setLayoutParams(ilp);
            card.addView(in);
        }
        if (!result.isEmpty()) {
            TextView res = new TextView(this);
            res.setText(result);
            res.setTextSize(14);
            res.setTextColor(Ui.INK_700);
            res.setLineSpacing(Ui.dp(this, 3), 1f);
            res.setPadding(0, Ui.dp(this, 8), 0, 0);
            card.addView(res);
        }
        if ("pending".equalsIgnoreCase(status) && available) {
            card.addView(Ui.spacer(this, 10));
            LinearLayout actions = Ui.row(this);
            Button apply = Ui.smallButton(this, "تطبيق", true);
            Button reject = Ui.smallButton(this, "رفض", false);
            LinearLayout.LayoutParams ap = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            ap.setMarginEnd(Ui.dp(this, 8));
            apply.setLayoutParams(ap);
            apply.setOnClickListener(v -> toolAction("apply", id, apply));
            reject.setOnClickListener(v -> toolAction("reject", id, reject));
            actions.addView(apply);
            actions.addView(reject);
            card.addView(actions);
        }
        return card;
    }

    private void toolAction(String action, String toolId, Button trigger) {
        JSONObject body = new JSONObject();
        try { body.put("tool_id", toolId); } catch (Exception ignored) {}
        trigger.setEnabled(false);
        trigger.setAlpha(0.55f);
        toast("apply".equals(action) ? "جارٍ تنفيذ الإجراء..." : "جارٍ رفض الإجراء...");
        apiCall(true, "/api/mobile/agent/" + action, body, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                boolean applied = Json.bool(json, true, "applied");
                if ("apply".equals(action) && !applied) {
                    String msg = ErrorText.clean(Json.str(json, "message"), ErrorText.TOOL_FAILED);
                    if (!msg.isEmpty()) toast(msg);
                }
                renderAgent(true, "", Json.obj(json, "session", "Session"));
            }
            @Override public void error(String message) {
                trigger.setEnabled(true);
                trigger.setAlpha(1f);
                toast(message);
            }
        });
    }

    private String toolLabel(String name) {
        switch (name) {
            case "create_tenant": return "إنشاء المتجر";
            case "update_branding": return "تعديل هوية المتجر";
            case "add_category": return "إضافة قسم";
            case "add_listing": return "إضافة منتج";
            case "list_tenants": return "عرض المتاجر";
            case "publish_store": return "نشر المتجر";
            case "set_categories": return "تحديث الفئات";
            case "set_branding": return "تحديث الهوية";
            case "set_regions": return "تحديث المدن";
            case "set_roles": return "تحديث الأدوار";
            case "set_attributes": return "تحديث الخصائص";
            case "set_pwa": return "تحديث PWA";
            default: return name == null || name.isEmpty() ? "إجراء" : name;
        }
    }

    private String statusLabel(String status) {
        if ("pending".equalsIgnoreCase(status)) return "بانتظار موافقتك";
        if ("applied".equalsIgnoreCase(status)) return "تم التطبيق";
        if ("rejected".equalsIgnoreCase(status)) return "مرفوض";
        if ("error".equalsIgnoreCase(status)) return "فشل التنفيذ";
        return Ui.orDash(status);
    }

    private String shorten(String s, int max) {
        if (s == null) return "";
        String one = s.replace('\n', ' ').trim();
        return one.length() <= max ? one : one.substring(0, max) + "…";
    }

    // ─── المتاجر والمعاينة والإعدادات ─────────────────────────────────

    private void showStores() {
        showContentLoading("جارٍ تحميل متاجرك...");
        apiCall(false, "/api/mobile/stores", null, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                JSONArray arr = Json.arr(json, "stores");
                storesCache = arr != null ? arr : new JSONArray();
                renderStores();
            }
            @Override public void error(String message) {
                setContent(retryContent(message, MainActivity.this::showStores));
            }
        });
    }

    private void renderStores() {
        LinearLayout root = Ui.column(this);
        LinearLayout head = Ui.row(this);
        head.setGravity(Gravity.TOP);
        LinearLayout headCol = Ui.column(this);
        Ui.weight(headCol, 1f);
        headCol.addView(Ui.eyebrow(this, "إدارة المتاجر", Ui.PRIMARY_700));
        headCol.addView(Ui.spacer(this, 5));
        headCol.addView(Ui.title(this, "متاجري"));
        TextView sub = Ui.muted(this, "معاينة مباشرة وإعدادات سريعة لهوية كل متجر.");
        sub.setPadding(0, Ui.dp(this, 6), 0, 0);
        headCol.addView(sub);
        head.addView(headCol);
        Button refresh = Ui.smallButton(this, "تحديث", false);
        LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        rlp.setMarginStart(Ui.dp(this, 8));
        refresh.setLayoutParams(rlp);
        refresh.setOnClickListener(v -> showStores());
        head.addView(refresh);
        root.addView(head);
        root.addView(Ui.spacer(this, 14));

        if (storesCache == null || storesCache.length() == 0) {
            LinearLayout empty = Ui.card(this);
            empty.setGravity(Gravity.CENTER_HORIZONTAL);
            empty.setPadding(Ui.dp(this, 22), Ui.dp(this, 28), Ui.dp(this, 22), Ui.dp(this, 26));
            ImageView icon = new ImageView(this);
            icon.setImageResource(R.drawable.ic_tab_stores);
            icon.setColorFilter(Ui.PRIMARY_700);
            icon.setLayoutParams(new LinearLayout.LayoutParams(Ui.dp(this, 30), Ui.dp(this, 30)));
            empty.addView(icon);
            empty.addView(Ui.spacer(this, 12));
            TextView eh = Ui.heading(this, "لا توجد متاجر بعد");
            empty.addView(eh);
            empty.addView(Ui.spacer(this, 8));
            TextView eb = Ui.body(this, "افتح الوكيل واكتب فكرة متجرك، وسيبني لك متجراً متعدد البائعين جاهزاً للإنتاج.");
            eb.setTextSize(14);
            eb.setTextColor(Ui.INK_700);
            eb.setGravity(Gravity.CENTER);
            empty.addView(eb);
            empty.addView(Ui.spacer(this, 16));
            Button go = Ui.button(this, "ابدأ مع الوكيل", true);
            go.setOnClickListener(v -> selectTab(TAB_AGENT));
            empty.addView(go);
            root.addView(empty);
        } else {
            for (int i = 0; i < storesCache.length(); i++) {
                JSONObject store = storesCache.optJSONObject(i);
                if (store != null) root.addView(buildStoreCard(store));
            }
        }
        setContent(paddedContent(root));
    }

    private View buildStoreCard(JSONObject store) {
        LinearLayout card = Ui.card(this);
        String name = Json.str(store, "name");
        String slug = Json.str(store, "slug");
        String city = Json.str(store, "city");
        String tagline = Json.str(store, "tag_line");
        boolean suspended = Json.bool(store, false, "is_suspended");
        String displayName = name.isEmpty() ? slug : name;

        LinearLayout top = Ui.row(this);
        top.setGravity(Gravity.TOP);

        int brand = Ui.color(Json.str(store, "brand_color"), Ui.PRIMARY);
        TextView mono = new TextView(this);
        mono.setText(displayName.isEmpty() ? "و" : displayName.substring(0, 1));
        mono.setTextColor(Color.WHITE);
        mono.setTextSize(20);
        mono.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        mono.setIncludeFontPadding(false);
        mono.setGravity(Gravity.CENTER);
        mono.setBackground(Ui.round(brand, 14, this));
        LinearLayout.LayoutParams mlp = new LinearLayout.LayoutParams(Ui.dp(this, 46), Ui.dp(this, 46));
        mlp.setMarginEnd(Ui.dp(this, 12));
        mono.setLayoutParams(mlp);
        top.addView(mono);

        LinearLayout info = Ui.column(this);
        Ui.weight(info, 1f);
        TextView title = Ui.heading(this, displayName);
        title.setTextSize(17);
        title.setMaxLines(1);
        title.setEllipsize(android.text.TextUtils.TruncateAt.END);
        info.addView(title);
        TextView meta = Ui.muted(this, slug + (city.isEmpty() ? "" : " · " + city));
        meta.setTextSize(12);
        meta.setPadding(0, Ui.dp(this, 4), 0, 0);
        meta.setMaxLines(1);
        meta.setEllipsize(android.text.TextUtils.TruncateAt.END);
        info.addView(meta);
        top.addView(info);

        TextView status = suspended ? Ui.chipDanger(this, "موقوف") : Ui.chipSuccess(this, "نشط");
        LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        slp.setMarginStart(Ui.dp(this, 8));
        status.setLayoutParams(slp);
        top.addView(status);
        card.addView(top);

        if (!tagline.isEmpty()) {
            TextView tl = Ui.body(this, tagline);
            tl.setTextSize(14);
            tl.setTextColor(Ui.INK_700);
            tl.setPadding(0, Ui.dp(this, 12), 0, 0);
            card.addView(tl);
        }
        card.addView(Ui.spacer(this, 14));
        card.addView(Ui.divider(this));
        card.addView(Ui.spacer(this, 12));

        LinearLayout actions = Ui.row(this);
        Button preview = Ui.smallButton(this, "معاينة الصفحة", true);
        Button settings = Ui.smallButton(this, "الإعدادات السريعة", false);
        LinearLayout.LayoutParams pp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        preview.setLayoutParams(pp);
        LinearLayout.LayoutParams sp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        sp.setMarginStart(Ui.dp(this, 10));
        settings.setLayoutParams(sp);
        preview.setOnClickListener(v -> {
            String url = Json.str(store, "preview_url");
            if (url.isEmpty()) { toast("رابط المعاينة غير متاح"); return; }
            Intent i = new Intent(this, PreviewActivity.class);
            i.putExtra("url", url);
            i.putExtra("title", displayName);
            startActivity(i);
        });
        settings.setOnClickListener(v -> renderSettings(store));
        actions.addView(preview);
        actions.addView(settings);
        card.addView(actions);
        return card;
    }

    private void renderSettings(JSONObject store) {
        String slug = Json.str(store, "slug");
        String displayName = Json.str(store, "name");
        if (displayName.isEmpty()) displayName = slug;

        LinearLayout root = Ui.column(this);
        LinearLayout head = Ui.row(this);
        Button back = Ui.smallButton(this, "→ رجوع", false);
        back.setOnClickListener(v -> {
            if (storesCache != null) renderStores(); else showStores();
        });
        head.addView(back);

        LinearLayout titleCol = Ui.column(this);
        Ui.weight(titleCol, 1f);
        titleCol.setPadding(Ui.dp(this, 12), 0, 0, 0);
        TextView title = Ui.title(this, "الإعدادات السريعة");
        title.setTextSize(22);
        titleCol.addView(title);
        TextView sub = Ui.muted(this, displayName);
        sub.setPadding(0, Ui.dp(this, 4), 0, 0);
        titleCol.addView(sub);
        head.addView(titleCol);
        root.addView(head);
        root.addView(Ui.spacer(this, 14));

        LinearLayout form = Ui.card(this);
        form.addView(Ui.subheading(this, "بيانات المتجر"));
        form.addView(Ui.spacer(this, 12));

        form.addView(Ui.label(this, "اسم المتجر"));
        form.addView(Ui.spacer(this, 6));
        EditText name = Ui.input(this, "اسم المتجر", false);
        name.setText(Json.str(store, "name"));
        form.addView(name);

        form.addView(Ui.spacer(this, 12));
        form.addView(Ui.label(this, "الوصف المختصر"));
        form.addView(Ui.spacer(this, 6));
        EditText tagline = Ui.input(this, "جملة تعريفية قصيرة", true);
        tagline.setText(Json.str(store, "tag_line"));
        form.addView(tagline);

        form.addView(Ui.spacer(this, 12));
        form.addView(Ui.label(this, "المدينة"));
        form.addView(Ui.spacer(this, 6));
        EditText city = Ui.input(this, "المدينة", false);
        city.setText(Json.str(store, "city"));
        form.addView(city);

        form.addView(Ui.spacer(this, 16));
        form.addView(Ui.divider(this));
        form.addView(Ui.spacer(this, 16));
        form.addView(Ui.subheading(this, "الهوية البصرية"));
        form.addView(Ui.spacer(this, 12));
        form.addView(Ui.label(this, "لون الهوية"));
        form.addView(Ui.spacer(this, 6));

        LinearLayout colorRow = Ui.row(this);
        final View swatchPreview = new View(this);
        String existingColor = Json.str(store, "brand_color");
        String colorInit = existingColor.isEmpty() ? "#198754" : existingColor;
        swatchPreview.setBackground(Ui.stroke(Ui.color(colorInit, Ui.PRIMARY), Ui.LINE, 12, 1f, this));
        LinearLayout.LayoutParams pvlp = new LinearLayout.LayoutParams(Ui.dp(this, 46), Ui.dp(this, 46));
        pvlp.setMarginEnd(Ui.dp(this, 10));
        swatchPreview.setLayoutParams(pvlp);
        colorRow.addView(swatchPreview);
        EditText color = Ui.input(this, "#198754", false);
        color.setText(colorInit);
        color.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {
                swatchPreview.setBackground(Ui.stroke(Ui.color(s.toString(), Ui.PRIMARY), Ui.LINE, 12, 1f, MainActivity.this));
            }
            @Override public void afterTextChanged(Editable s) {}
        });
        Ui.weight(color, 1f);
        colorRow.addView(color);
        form.addView(colorRow);

        LinearLayout swatches = new LinearLayout(this);
        swatches.setOrientation(LinearLayout.HORIZONTAL);
        swatches.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        swatches.setPadding(0, Ui.dp(this, 10), 0, 0);
        String[] palette = {"#198754", "#0F5132", "#E8833A", "#2563EB", "#0F172A"};
        for (int i = 0; i < palette.length; i++) {
            final String hex = palette[i];
            View dot = new View(this);
            dot.setBackground(Ui.ripple(Ui.circle(Ui.color(hex, Ui.PRIMARY), 0x1A0F172A, 1f, this), 0x33FFFFFF));
            dot.setClickable(true);
            dot.setContentDescription("اللون " + hex);
            LinearLayout.LayoutParams dlp = new LinearLayout.LayoutParams(Ui.dp(this, 28), Ui.dp(this, 28));
            dlp.setMarginEnd(Ui.dp(this, 8));
            dot.setLayoutParams(dlp);
            dot.setOnClickListener(v -> color.setText(hex));
            swatches.addView(dot);
        }
        form.addView(swatches);

        form.addView(Ui.spacer(this, 16));
        form.addView(Ui.divider(this));
        form.addView(Ui.spacer(this, 16));
        form.addView(Ui.subheading(this, "إعدادات الدخول والسلة"));

        form.addView(Ui.spacer(this, 12));
        form.addView(Ui.label(this, "قناة دخول عملاء المتجر"));
        form.addView(Ui.spacer(this, 6));
        String authInit = Json.str(store, "auth_channel");
        if (!"phone".equals(authInit) && !"email".equals(authInit)) authInit = "phone";
        final String[] authValue = {authInit};
        form.addView(choiceRow(
                new String[]{"هاتف", "بريد إلكتروني"},
                new String[]{"phone", "email"},
                authInit, authValue));

        form.addView(Ui.spacer(this, 14));
        form.addView(Ui.label(this, "نمط السلة"));
        form.addView(Ui.spacer(this, 6));
        String cartInit = Json.str(store, "cart_mode");
        if (!"mixed".equals(cartInit) && !"per_vendor".equals(cartInit)) cartInit = "mixed";
        final String[] cartValue = {cartInit};
        form.addView(choiceRow(
                new String[]{"سلة موحّدة", "سلة لكل بائع"},
                new String[]{"mixed", "per_vendor"},
                cartInit, cartValue));

        form.addView(Ui.spacer(this, 20));
        Button save = Ui.button(this, "حفظ الإعدادات", true);
        form.addView(save);
        root.addView(form);

        save.setOnClickListener(v -> {
            JSONObject body = new JSONObject();
            try {
                body.put("name", name.getText().toString().trim());
                body.put("tag_line", tagline.getText().toString().trim());
                body.put("city", city.getText().toString().trim());
                body.put("brand_color", color.getText().toString().trim());
                body.put("auth_channel", authValue[0]);
                body.put("cart_mode", cartValue[0]);
            } catch (Exception ignored) {}
            save.setEnabled(false);
            save.setAlpha(0.55f);
            save.setText("جارٍ الحفظ...");
            apiCall(true, "/api/mobile/stores/" + slug + "/settings", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    save.setEnabled(true);
                    save.setAlpha(1f);
                    save.setText("حفظ الإعدادات");
                    toast("تم حفظ الإعدادات");
                    showStores();
                }
                @Override public void error(String message) {
                    save.setEnabled(true);
                    save.setAlpha(1f);
                    save.setText("حفظ الإعدادات");
                    toast(message);
                }
            });
        });
        setContent(paddedContent(root));
    }

    private LinearLayout choiceRow(String[] labels, String[] values, String initial, final String[] holder) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        final TextView[] chips = new TextView[labels.length];
        holder[0] = initial;
        for (int i = 0; i < labels.length; i++) {
            final String value = values[i];
            TextView chip = new TextView(this);
            chip.setText(labels[i]);
            chip.setGravity(Gravity.CENTER);
            chip.setTextSize(13);
            chip.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
            chip.setIncludeFontPadding(false);
            chip.setPadding(Ui.dp(this, 12), Ui.dp(this, 12), Ui.dp(this, 12), Ui.dp(this, 12));
            chip.setClickable(true);
            chip.setFocusable(true);
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
            if (i > 0) lp.setMarginStart(Ui.dp(this, 8));
            chip.setLayoutParams(lp);
            chip.setOnClickListener(v -> {
                holder[0] = value;
                for (int j = 0; j < chips.length; j++) {
                    styleChoiceChip(chips[j], values[j].equals(holder[0]));
                }
            });
            chips[i] = chip;
            row.addView(chip);
        }
        for (int i = 0; i < labels.length; i++) {
            styleChoiceChip(chips[i], values[i].equals(initial));
        }
        return row;
    }

    private void styleChoiceChip(TextView chip, boolean active) {
        chip.setBackground(Ui.ripple(active
                ? Ui.stroke(Ui.PRIMARY_50, Ui.PRIMARY, 12, 1.5f, this)
                : Ui.stroke(Ui.CARD, Ui.LINE, 12, 1.2f, this), 0x140F172A));
        chip.setTextColor(active ? Ui.PRIMARY_700 : Ui.INK_700);
    }

    // ─── الباقات والدفع عبر Google Play ──────────────────────────────

    private void showPlans() {
        showContentLoading("جارٍ تحميل الباقات...");
        apiCall(false, "/api/mobile/plans", null, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                plansCache = Json.arr(json, "plans");
                renderPlans(json);
            }
            @Override public void error(String message) {
                setContent(retryContent(message, MainActivity.this::showPlans));
            }
        });
    }

    private void renderPlans(JSONObject payload) {
        LinearLayout root = Ui.column(this);
        root.addView(Ui.eyebrow(this, "الاشتراكات", Ui.PRIMARY_700));
        root.addView(Ui.spacer(this, 5));
        root.addView(Ui.title(this, "الباقات"));
        TextView sub = Ui.muted(this,
                "الدفع داخل التطبيق يتم عبر Google Play. تتجدد الاشتراكات تلقائياً ويمكن إلغاؤها من Google Play.");
        sub.setPadding(0, Ui.dp(this, 6), 0, 0);
        root.addView(sub);
        root.addView(Ui.spacer(this, 14));

        boolean trialActive = inTrial();
        if (me != null) {
            LinearLayout current = new LinearLayout(this);
            current.setOrientation(LinearLayout.VERTICAL);
            current.setBackground(Ui.stroke(trialActive ? Ui.WARN_CARD : Ui.PRIMARY_50,
                    trialActive ? Ui.WARN_LINE : Ui.PRIMARY_100, 16, 1.2f, this));
            current.setPadding(Ui.dp(this, 18), Ui.dp(this, 16), Ui.dp(this, 18), Ui.dp(this, 16));
            LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            clp.bottomMargin = Ui.dp(this, 14);
            current.setLayoutParams(clp);

            current.addView(Ui.eyebrow(this, trialActive ? "فترتك الحالية" : "باقتك الحالية",
                    trialActive ? Ui.WARNING_TEXT : Ui.PRIMARY_700));
            current.addView(Ui.spacer(this, 6));
            String planLabel = Json.str(me, "plan_label");
            if (trialActive && planLabel.isEmpty()) planLabel = "الباقة التجريبية المجانية";
            TextView planTitle = Ui.title(this,
                    planLabel.isEmpty() ? (trialActive ? "الباقة التجريبية المجانية" : "وسايل") : planLabel);
            planTitle.setTextSize(22);
            planTitle.setTextColor(trialActive ? Ui.WARNING_TEXT : Ui.PRIMARY_700);
            current.addView(planTitle);
            if (trialActive) {
                current.addView(Ui.spacer(this, 6));
                long days = trialDaysLeft();
                current.addView(Ui.body(this, days > 0
                        ? "تجربة مجانية لمدة 3 أيام · متبقٍ " + days + " أيام تقريباً"
                        : "تجربة مجانية لمدة 3 أيام · تنتهي اليوم"));
            }

            long used = Json.num(me, 0, "stores_used");
            long limit = Json.num(me, 0, "stores_limit");
            current.addView(Ui.spacer(this, 10));
            TextView usage = Ui.label(this,
                    "المتاجر المستخدمة: " + used + (limit > 0 ? " من " + limit : ""));
            usage.setTextColor(Ui.INK_700);
            current.addView(usage);
            current.addView(Ui.spacer(this, 8));
            if (limit > 0) {
                float ratio = Math.max(0f, Math.min(1f, used / (float) limit));
                LinearLayout track = new LinearLayout(this);
                track.setOrientation(LinearLayout.HORIZONTAL);
                track.setBackground(Ui.round(Ui.PRIMARY_100, 999, this));
                track.setLayoutParams(new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, Ui.dp(this, 8)));
                if (ratio > 0f) {
                    View fill = new View(this);
                    fill.setBackground(Ui.round(Ui.PRIMARY, 999, this));
                    track.addView(fill, new LinearLayout.LayoutParams(0, Ui.dp(this, 8), ratio));
                }
                if (ratio < 1f) {
                    View rest = new View(this);
                    track.addView(rest, new LinearLayout.LayoutParams(0, Ui.dp(this, 8), 1f - ratio));
                }
                current.addView(track);
            }
            current.addView(Ui.spacer(this, 12));
            boolean agentOn = Json.bool(me, false, "agent_available");
            current.addView(agentOn
                    ? Ui.chipSuccess(this, "الوكيل متاح")
                    : Ui.chipNeutral(this, "الوكيل غير متاح حالياً"));
            root.addView(current);
        }

        boolean billingReady = Json.bool(payload, false, "billing_ready");
        if (!billingReady) {
            LinearLayout notice = new LinearLayout(this);
            notice.setOrientation(LinearLayout.VERTICAL);
            notice.setBackground(Ui.stroke(Ui.WARN_CARD, Ui.WARN_LINE, 16, 1f, this));
            notice.setPadding(Ui.dp(this, 18), Ui.dp(this, 16), Ui.dp(this, 18), Ui.dp(this, 16));
            LinearLayout.LayoutParams nlp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            nlp.bottomMargin = Ui.dp(this, 14);
            notice.setLayoutParams(nlp);
            TextView nh = Ui.heading(this, "الدفع عبر Google Play قيد التهيئة");
            nh.setTextColor(Ui.WARNING_TEXT);
            notice.addView(nh);
            notice.addView(Ui.spacer(this, 6));
            notice.addView(Ui.body(this, "فعّل منتجات الاشتراك في Play Console وأكمل ربط الخادم بحساب الخدمة."));
            root.addView(notice);
        }

        String currentTier = me != null ? Json.str(me, "tier") : "";
        if (plansCache != null) {
            for (int i = 0; i < plansCache.length(); i++) {
                JSONObject plan = plansCache.optJSONObject(i);
                if (plan == null) continue;
                String tier = Json.str(plan, "tier");
                String label = Json.str(plan, "label_ar");
                long price = Json.num(plan, 0, "price_sar");
                String channel = Json.str(plan, "purchase_channel");
                String productId = Json.str(plan, "product_id");
                boolean ready = Json.bool(plan, false, "ready");
                boolean isCurrent = !trialActive && !currentTier.isEmpty() && tier.equalsIgnoreCase(currentTier);

                LinearLayout card = Ui.card(this);
                if (isCurrent) {
                    card.setBackground(Ui.stroke(Ui.CARD, Ui.PRIMARY, 16, 1.5f, this));
                }
                LinearLayout top = Ui.row(this);
                TextView title = Ui.heading(this, label);
                title.setTextSize(18);
                Ui.weight(title, 1f);
                top.addView(title);
                if (isCurrent) {
                    LinearLayout.LayoutParams chipLp = new LinearLayout.LayoutParams(
                            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                    chipLp.setMarginStart(Ui.dp(this, 8));
                    TextView currentChip = Ui.chipPrimary(this, "الحالية");
                    currentChip.setLayoutParams(chipLp);
                    top.addView(currentChip);
                }
                card.addView(top);

                LinearLayout priceRow = new LinearLayout(this);
                priceRow.setOrientation(LinearLayout.HORIZONTAL);
                priceRow.setGravity(Gravity.CENTER_VERTICAL);
                priceRow.setLayoutParams(new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
                priceRow.setPadding(0, Ui.dp(this, 10), 0, Ui.dp(this, 8));
                if (price <= 0) {
                    TextView free = Ui.title(this, "مجاني");
                    free.setTextSize(24);
                    priceRow.addView(free);
                } else {
                    TextView amount = Ui.title(this, String.valueOf(price));
                    amount.setTextSize(28);
                    priceRow.addView(amount);
                    TextView unit = Ui.muted(this, "ر.س / شهرياً");
                    unit.setPadding(Ui.dp(this, 6), 0, 0, Ui.dp(this, 3));
                    priceRow.addView(unit);
                }
                card.addView(priceRow);

                addFeature(card, "المتاجر المتاحة: " + Json.num(plan, 0, "stores_max"));
                long analyses = Json.num(plan, 0, "analyses_per_month");
                if (analyses > 0) addFeature(card, "التحليلات الشهرية: " + analyses);
                long refines = Json.num(plan, 0, "refines_per_month");
                if (refines > 0) addFeature(card, "تعديلات الوكيل الشهرية: " + refines);
                if (Json.bool(plan, false, "allow_export")) addFeature(card, "تصدير بيانات المتجر متاح");

                if ("google_play".equalsIgnoreCase(channel)) {
                    card.addView(Ui.spacer(this, 12));
                    Button buy = Ui.button(this, "اشترك عبر Google Play", true);
                    boolean enabled = billingReady && ready && productId != null && !productId.isEmpty();
                    buy.setEnabled(enabled);
                    if (!enabled) {
                        buy.setText("غير متاح حالياً");
                        buy.setAlpha(0.55f);
                    }
                    buy.setOnClickListener(v -> buyPlan(productId));
                    card.addView(buy);
                    TextView note = Ui.caption(this, "السعر النهائي يظهر في نافذة Google Play قبل تأكيد الدفع.");
                    note.setGravity(Gravity.CENTER);
                    note.setPadding(0, Ui.dp(this, 8), 0, 0);
                    card.addView(note);
                } else {
                    card.addView(Ui.spacer(this, 10));
                    card.addView(Ui.chipPrimary(this, "الباقة المجانية الأساسية"));
                }
                root.addView(card);
            }
        }
        setContent(paddedContent(root));
    }

    private void addFeature(LinearLayout parent, String text) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        row.setPadding(0, Ui.dp(this, 4), 0, Ui.dp(this, 4));
        View dot = new View(this);
        dot.setBackground(Ui.circle(Ui.PRIMARY, 0, 0, this));
        LinearLayout.LayoutParams dlp = new LinearLayout.LayoutParams(Ui.dp(this, 6), Ui.dp(this, 6));
        dlp.setMarginEnd(Ui.dp(this, 8));
        dot.setLayoutParams(dlp);
        row.addView(dot);
        TextView label = Ui.body(this, text);
        label.setTextSize(14);
        label.setTextColor(Ui.INK_700);
        row.addView(label);
        parent.addView(row);
    }

    private void buyPlan(String productId) {
        if (!billingReady) { toast("خدمة Google Play غير متصلة الآن"); return; }
        if (productId == null || productId.isEmpty()) { toast("معرّف المنتج غير متاح"); return; }
        pendingProductId = productId;
        List<QueryProductDetailsParams.Product> products = new ArrayList<>();
        products.add(QueryProductDetailsParams.Product.newBuilder()
                .setProductId(productId)
                .setProductType(BillingClient.ProductType.SUBS)
                .build());
        QueryProductDetailsParams params = QueryProductDetailsParams.newBuilder()
                .setProductList(products).build();
        billing.queryProductDetailsAsync(params, (result, queryResult) -> {
            List<ProductDetails> detailsList = queryResult == null ? null : queryResult.getProductDetailsList();
            if (result.getResponseCode() != BillingClient.BillingResponseCode.OK
                    || detailsList == null || detailsList.isEmpty()) {
                toast("تعذّر جلب تفاصيل الاشتراك من Google Play");
                return;
            }
            ProductDetails details = detailsList.get(0);
            List<ProductDetails.SubscriptionOfferDetails> offers = details.getSubscriptionOfferDetails();
            if (offers == null || offers.isEmpty()) {
                toast("لا يوجد عرض اشتراك متاح لهذه الباقة");
                return;
            }
            String offerToken = offers.get(0).getOfferToken();
            BillingFlowParams.ProductDetailsParams pdParams =
                    BillingFlowParams.ProductDetailsParams.newBuilder()
                            .setProductDetails(details)
                            .setOfferToken(offerToken)
                            .build();
            BillingFlowParams.Builder flow = BillingFlowParams.newBuilder()
                    .setProductDetailsParamsList(java.util.Collections.singletonList(pdParams));
            if (playAccountId != null && !playAccountId.isEmpty()) {
                flow.setObfuscatedAccountId(playAccountId);
            }
            main.post(() -> {
                BillingResult r = billing.launchBillingFlow(MainActivity.this, flow.build());
                if (r.getResponseCode() != BillingClient.BillingResponseCode.OK) {
                    toast("تعذّر فتح نافذة الدفع. حاول مرة أخرى.");
                }
            });
        });
    }

    @Override
    public void onPurchasesUpdated(@NonNull BillingResult result, List<Purchase> purchases) {
        if (result.getResponseCode() == BillingClient.BillingResponseCode.OK && purchases != null) {
            for (Purchase purchase : purchases) {
                if (purchase.getPurchaseState() == Purchase.PurchaseState.PURCHASED) {
                    verifyPurchase(purchase);
                } else if (purchase.getPurchaseState() == Purchase.PurchaseState.PENDING) {
                    toast("الدفع قيد المعالجة. سيتم تفعيل الاشتراك تلقائياً عند اكتماله.");
                }
            }
        } else if (result.getResponseCode() == BillingClient.BillingResponseCode.USER_CANCELED) {
            toast("تم إلغاء عملية الدفع");
        } else if (result.getResponseCode() == BillingClient.BillingResponseCode.ITEM_ALREADY_OWNED) {
            refreshOwnedPurchases(true);
        } else {
            toast("لم يكتمل الدفع عبر Google Play");
        }
    }

    private void refreshOwnedPurchases(boolean force) {
        if (!billingReady || token.isEmpty()) return;
        QueryPurchasesParams params = QueryPurchasesParams.newBuilder()
                .setProductType(BillingClient.ProductType.SUBS).build();
        billing.queryPurchasesAsync(params, (result, purchases) -> {
            if (result.getResponseCode() != BillingClient.BillingResponseCode.OK || purchases == null) return;
            String lastToken = prefs.getString("verified_purchase_token", "");
            long lastAt = prefs.getLong("last_play_check", 0);
            for (Purchase purchase : purchases) {
                if (purchase.getPurchaseState() != Purchase.PurchaseState.PURCHASED) continue;
                boolean same = purchase.getPurchaseToken().equals(lastToken);
                if (force || !same || lastAt + 12 * 3600_000L < System.currentTimeMillis()) {
                    verifyPurchase(purchase);
                    break;
                }
            }
        });
    }

    private void verifyPurchase(Purchase purchase) {
        String productId = "";
        List<String> products = purchase.getProducts();
        if (products != null && !products.isEmpty()) productId = products.get(0);
        if (productId.isEmpty()) productId = pendingProductId == null ? "" : pendingProductId;
        final String pid = productId;
        JSONObject body = new JSONObject();
        try {
            body.put("purchase_token", purchase.getPurchaseToken());
            body.put("product_id", pid);
        } catch (Exception ignored) {}
        apiCall(true, "/api/mobile/billing/play/verify", body, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                prefs.edit()
                        .putString("verified_purchase_token", purchase.getPurchaseToken())
                        .putLong("last_play_check", System.currentTimeMillis())
                        .apply();
                toast("تم تفعيل الاشتراك: " + Json.str(json, "tier"));
                loadMe();
            }
            @Override public void error(String message) {
                toast(message);
            }
        });
    }

    @Override
    public void onBackPressed() {
        if (token.isEmpty()) {
            if (publicScreen == 2 || publicScreen == 3) {
                showLoginStep1(lastLoginEmail);
                return;
            }
            if (publicScreen == 1) {
                showHome();
                return;
            }
            super.onBackPressed();
            return;
        }
        if (tab != TAB_HOME) {
            selectTab(TAB_HOME);
        } else {
            super.onBackPressed();
        }
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        io.shutdownNow();
    }
}
