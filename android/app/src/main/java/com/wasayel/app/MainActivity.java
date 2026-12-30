package com.wasayel.app;

import android.app.Activity;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import androidx.annotation.NonNull;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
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
    private static final int TAB_AGENT = 0;
    private static final int TAB_STORES = 1;
    private static final int TAB_PLANS = 2;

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
    private int tab = TAB_AGENT;
    private FrameLayout contentBox;
    private final Button[] navButtons = new Button[3];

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
        if (token.isEmpty()) showLogin();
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
                if (token.isEmpty()) showLogin();
            }

            @Override
            public void error(String message) {
                googleClientId = "";
                passwordLoginEnabled = false;
            }
        });
    }

    private void apiCall(boolean post, String path, JSONObject body, ApiCallback cb) {
        io.execute(() -> {
            try {
                JSONObject res = post ? api.post(path, body, token) : api.get(path, token);
                main.post(() -> cb.ok(res));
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
                String finalMsg = msg;
                main.post(() -> cb.error(finalMsg));
            } catch (Exception e) {
                main.post(() -> cb.error("تعذّر الاتصال بالخادم. تحقق من الإنترنت وحاول مرة أخرى."));
            }
        });
    }

    private void toast(String msg) {
        Toast.makeText(this, msg, Toast.LENGTH_LONG).show();
    }

    // ─── الدخول ───────────────────────────────────────────────────────

    private View scrollPage(LinearLayout inner) {
        ScrollView sv = new ScrollView(this);
        sv.setBackgroundColor(Ui.BG);
        sv.setFillViewport(true);
        sv.addView(inner);
        return sv;
    }

    private LinearLayout paddedColumn() {
        LinearLayout l = Ui.column(this);
        l.setPadding(Ui.dp(this, 22), Ui.dp(this, 34), Ui.dp(this, 22), Ui.dp(this, 28));
        return l;
    }

    private void showLogin() {
        LinearLayout root = paddedColumn();
        TextView brand = Ui.title(this, "وسايل");
        brand.setTextSize(34);
        brand.setTextColor(Ui.PRIMARY);
        root.addView(brand);
        TextView sub = Ui.body(this, "وكيل ذكاء اصطناعي يبني متجرك متعدد البائعين جاهزاً للإنتاج في دقائق");
        sub.setTextColor(Ui.MUTED);
        sub.setPadding(0, Ui.dp(this, 6), 0, Ui.dp(this, 24));
        root.addView(sub);

        LinearLayout googleCard = Ui.card(this);
        Button google = Ui.button(this, "المتابعة عبر Google", true);
        google.setOnClickListener(v -> startGoogleSignIn());
        googleCard.addView(google);
        TextView googleHint = Ui.muted(this, "بدون كلمة مرور — اختر حسابك ثم تابع، وسنأخذ اسمك وصورتك.");
        googleHint.setPadding(0, Ui.dp(this, 8), 0, 0);
        googleCard.addView(googleHint);
        root.addView(googleCard);

        TextView divider = Ui.muted(this, "أو الدخول برمز التحقق (هاتف / بريد)");
        divider.setGravity(Gravity.CENTER);
        divider.setPadding(0, Ui.dp(this, 4), 0, Ui.dp(this, 12));
        root.addView(divider);

        LinearLayout otpCard = Ui.card(this);
        EditText subject = Ui.input(this, "رقم الهاتف أو البريد الإلكتروني", false);
        otpCard.addView(subject);
        otpCard.addView(Ui.spacer(this, 10));
        Button send = Ui.button(this, "إرسال رمز التحقق", false);
        otpCard.addView(send);
        otpCard.addView(Ui.spacer(this, 10));
        EditText code = Ui.input(this, "رمز التحقق", false);
        code.setInputType(InputType.TYPE_CLASS_NUMBER);
        otpCard.addView(code);
        otpCard.addView(Ui.spacer(this, 10));
        Button verify = Ui.button(this, "دخول", true);
        otpCard.addView(verify);
        root.addView(otpCard);

        send.setOnClickListener(v -> {
            String s = subject.getText().toString().trim();
            if (s.isEmpty()) { toast("أدخل رقم الهاتف أو البريد"); return; }
            JSONObject body = new JSONObject();
            try {
                body.put("channel", s.contains("@") ? "email" : "phone");
                body.put("subject", s);
            } catch (Exception ignored) {}
            send.setEnabled(false);
            apiCall(true, "/api/mobile/auth/send", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    send.setEnabled(true);
                    toast("أُرسل الرمز. تحقق من هاتفك أو بريدك.");
                }
                @Override public void error(String message) {
                    send.setEnabled(true);
                    toast(message);
                }
            });
        });

        verify.setOnClickListener(v -> {
            String s = subject.getText().toString().trim();
            String c = code.getText().toString().trim();
            if (s.isEmpty() || c.isEmpty()) { toast("أدخل المعرّف والرمز"); return; }
            JSONObject body = new JSONObject();
            try {
                body.put("channel", s.contains("@") ? "email" : "phone");
                body.put("subject", s);
                body.put("code", c);
            } catch (Exception ignored) {}
            verify.setEnabled(false);
            apiCall(true, "/api/mobile/auth/verify", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    verify.setEnabled(true);
                    acceptAuth(json);
                }
                @Override public void error(String message) {
                    verify.setEnabled(true);
                    toast(message);
                }
            });
        });

        if (passwordLoginEnabled) {
            TextView passwordDivider = Ui.muted(this, "أو الدخول بالإيميل وكلمة المرور");
            passwordDivider.setGravity(Gravity.CENTER);
            passwordDivider.setPadding(0, Ui.dp(this, 4), 0, Ui.dp(this, 12));
            root.addView(passwordDivider);

            LinearLayout passwordCard = Ui.card(this);
            EditText email = Ui.input(this, "البريد الإلكتروني", false);
            email.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
            passwordCard.addView(email);
            passwordCard.addView(Ui.spacer(this, 10));
            EditText password = Ui.input(this, "كلمة المرور", false);
            password.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD);
            passwordCard.addView(password);
            passwordCard.addView(Ui.spacer(this, 10));
            Button passwordLogin = Ui.button(this, "دخول", true);
            passwordCard.addView(passwordLogin);
            root.addView(passwordCard);

            passwordLogin.setOnClickListener(v -> {
                String e = email.getText().toString().trim();
                String p = password.getText().toString();
                if (e.isEmpty() || p.isEmpty()) { toast("أدخل البريد الإلكتروني وكلمة المرور"); return; }
                JSONObject body = new JSONObject();
                try {
                    body.put("email", e);
                    body.put("password", p);
                } catch (Exception ignored) {}
                passwordLogin.setEnabled(false);
                apiCall(true, "/api/mobile/auth/password", body, new ApiCallback() {
                    @Override public void ok(JSONObject json) {
                        passwordLogin.setEnabled(true);
                        acceptAuth(json);
                    }
                    @Override public void error(String message) {
                        passwordLogin.setEnabled(true);
                        toast(message);
                    }
                });
            });
        }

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
        token = Json.str(json, "token");
        playAccountId = Json.str(json, "play_account_id");
        googlePicture = Json.str(json, "picture_url");
        prefs.edit()
                .putString("token", token)
                .putString("play_account_id", playAccountId)
                .putString("picture_url", googlePicture)
                .putString("full_name", Json.str(json, "full_name"))
                .apply();
        if (Json.bool(json, true, "consented")) {
            loadMe();
        } else {
            showConsent();
        }
    }

    private void showConsent() {
        LinearLayout root = paddedColumn();
        TextView title = Ui.title(this, "قبل أن نبدأ");
        root.addView(title);
        root.addView(Ui.spacer(this, 8));
        TextView body = Ui.body(this,
                "بالمتابعة توافق على شروط الاستخدام وسياسة الخصوصية لمنصة وسايل، " +
                "وتفويض الوكيل في إنشاء متجرك وإدارة إعداداته وفق طلباتك. " +
                "يمكنك مراجعة الشروط والسياسة في أي وقت من صفحات المنصة.");
        root.addView(body);
        root.addView(Ui.spacer(this, 12));
        LinearLayout links = Ui.row(this);
        Button terms = Ui.smallButton(this, "شروط الاستخدام", false);
        terms.setOnClickListener(v -> openUrl("https://wasayel.com/terms"));
        Button privacy = Ui.smallButton(this, "سياسة الخصوصية", false);
        privacy.setOnClickListener(v -> openUrl("https://wasayel.com/privacy"));
        links.addView(terms);
        links.addView(Ui.spacer(this, 8));
        links.addView(privacy);
        root.addView(links);
        root.addView(Ui.spacer(this, 18));
        CheckBox agree = new CheckBox(this);
        agree.setText("أوافق على الشروط وسياسة الخصوصية");
        agree.setTextColor(Ui.INK);
        agree.setTextSize(15);
        agree.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        root.addView(agree);
        root.addView(Ui.spacer(this, 14));
        Button accept = Ui.button(this, "متابعة", true);
        root.addView(accept);
        accept.setOnClickListener(v -> {
            if (!agree.isChecked()) { toast("يرجى الموافقة على الشروط أولاً"); return; }
            JSONObject payload = new JSONObject();
            try { payload.put("accepted", true); } catch (Exception ignored) {}
            accept.setEnabled(false);
            apiCall(true, "/api/mobile/consent/accept", payload, new ApiCallback() {
                @Override public void ok(JSONObject json) { accept.setEnabled(true); loadMe(); }
                @Override public void error(String message) { accept.setEnabled(true); toast(message); }
            });
        });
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
        token = "";
        me = null;
        prefs.edit().remove("token").apply();
        showLogin();
    }

    private void showLoading(String message) {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setGravity(Gravity.CENTER);
        root.setBackgroundColor(Ui.BG);
        TextView t = Ui.body(this, message);
        t.setTextColor(Ui.MUTED);
        root.addView(t);
        setContentView(root);
    }

    private void showRetry(String message, Runnable retry) {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setGravity(Gravity.CENTER);
        root.setPadding(Ui.dp(this, 28), Ui.dp(this, 28), Ui.dp(this, 28), Ui.dp(this, 28));
        root.setBackgroundColor(Ui.BG);
        TextView t = Ui.body(this, message);
        t.setGravity(Gravity.CENTER);
        root.addView(t);
        root.addView(Ui.spacer(this, 16));
        Button b = Ui.button(this, "إعادة المحاولة", true);
        b.setOnClickListener(v -> retry.run());
        root.addView(b);
        setContentView(root);
    }

    private View buildAvatar(String name, String pictureUrl) {
        int size = Ui.dp(this, 42);
        FrameLayout box = new FrameLayout(this);
        GradientDrawable bg = new GradientDrawable();
        bg.setShape(GradientDrawable.OVAL);
        bg.setColor(Ui.ACCENT);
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
        letter.setTextSize(18);
        letter.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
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
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(Ui.BG);

        String fullName = me != null ? Json.str(me, "full_name") : "";
        if (fullName.isEmpty() || "صاحِب المَشروع".equals(fullName))
            fullName = prefs.getString("full_name", fullName);
        String picture = me != null ? Json.str(me, "picture_url") : "";
        if (picture.isEmpty()) picture = googlePicture;

        LinearLayout top = Ui.row(this);
        top.setBackgroundColor(Ui.PRIMARY);
        top.setPadding(Ui.dp(this, 14), Ui.dp(this, 12), Ui.dp(this, 14), Ui.dp(this, 10));
        top.addView(buildAvatar(fullName, picture));
        View avatarGap = new View(this);
        avatarGap.setLayoutParams(new LinearLayout.LayoutParams(Ui.dp(this, 10), 1));
        top.addView(avatarGap);

        LinearLayout brandCol = Ui.column(this);
        brandCol.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        TextView brand = Ui.heading(this, "وسايل");
        brand.setTextColor(0xFFFFFFFF);
        brand.setTextSize(19);
        brandCol.addView(brand);
        if (!fullName.isEmpty()) {
            TextView user = Ui.body(this, fullName);
            user.setTextColor(0xFFFFFFFF);
            user.setTextSize(14);
            user.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
            brandCol.addView(user);
        }
        TextView tier = Ui.muted(this, planLine());
        tier.setTextColor(0xFFC9DED5);
        brandCol.addView(tier);
        top.addView(brandCol);

        Button account = Ui.smallButton(this, "تبديل الحساب", false);
        account.setTextColor(Ui.PRIMARY);
        account.setOnClickListener(v -> clearSessionAndLogin());
        top.addView(account);
        root.addView(top);

        contentBox = new FrameLayout(this);
        LinearLayout.LayoutParams contentLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f);
        contentBox.setLayoutParams(contentLp);
        root.addView(contentBox);

        LinearLayout nav = Ui.row(this);
        nav.setBackgroundColor(0xFFFFFFFF);
        nav.setPadding(Ui.dp(this, 10), Ui.dp(this, 8), Ui.dp(this, 10), Ui.dp(this, 10));
        String[] labels = {"الوكيل", "متاجري", "الباقات"};
        for (int i = 0; i < 3; i++) {
            final int idx = i;
            Button b = new Button(this);
            b.setText(labels[i]);
            b.setAllCaps(false);
            b.setTextSize(13);
            b.setTypeface(android.graphics.Typeface.DEFAULT_BOLD);
            b.setStateListAnimator(null);
            b.setPadding(Ui.dp(this, 4), Ui.dp(this, 8), Ui.dp(this, 4), Ui.dp(this, 8));
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, Ui.dp(this, 46), 1f);
            lp.setMargins(Ui.dp(this, 3), 0, Ui.dp(this, 3), 0);
            b.setLayoutParams(lp);
            b.setOnClickListener(v -> selectTab(idx));
            navButtons[i] = b;
            nav.addView(b);
        }
        root.addView(nav);
        setContentView(root);
        selectTab(TAB_AGENT);
    }

    private String planLine() {
        if (me == null) return "";
        String label = Json.str(me, "plan_label");
        long price = Json.num(me, 0, "price_sar");
        return label.isEmpty() ? "وسايل" : (label + (price > 0 ? " · " + price + " ر.س/شهر" : " · مجاني"));
    }

    private void selectTab(int index) {
        tab = index;
        for (int i = 0; i < 3; i++) {
            boolean active = i == index;
            navButtons[i].setTextColor(active ? 0xFFFFFFFF : Ui.MUTED);
            navButtons[i].setBackground(active ? Ui.round(Ui.PRIMARY, 12, this) : Ui.round(0x00000000, 12, this));
        }
        if (index == TAB_AGENT) showAgent();
        else if (index == TAB_STORES) showStores();
        else showPlans();
    }

    private void setContent(View view) {
        contentBox.removeAllViews();
        contentBox.addView(view);
    }

    private View paddedContent(LinearLayout inner) {
        ScrollView sv = new ScrollView(this);
        sv.setBackgroundColor(Ui.BG);
        sv.setFillViewport(true);
        inner.setPadding(Ui.dp(this, 16), Ui.dp(this, 16), Ui.dp(this, 16), Ui.dp(this, 20));
        sv.addView(inner);
        return sv;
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
        l.setGravity(Gravity.CENTER);
        l.setBackgroundColor(Ui.BG);
        TextView t = Ui.body(this, message);
        t.setTextColor(Ui.MUTED);
        l.addView(t);
        setContent(l);
    }

    private View retryContent(String message, Runnable retry) {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        l.setGravity(Gravity.CENTER);
        l.setPadding(Ui.dp(this, 24), Ui.dp(this, 24), Ui.dp(this, 24), Ui.dp(this, 24));
        l.setBackgroundColor(Ui.BG);
        TextView t = Ui.body(this, message);
        t.setGravity(Gravity.CENTER);
        l.addView(t);
        l.addView(Ui.spacer(this, 12));
        Button b = Ui.button(this, "إعادة المحاولة", true);
        b.setOnClickListener(v -> retry.run());
        l.addView(b);
        return l;
    }

    private void renderAgent(boolean available, String reason, JSONObject session) {
        LinearLayout root = Ui.column(this);
        LinearLayout head = Ui.row(this);
        LinearLayout headCol = Ui.column(this);
        headCol.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        headCol.addView(Ui.title(this, "وكيل وسايل"));
        TextView sub = Ui.muted(this, "أخبرني بفكرة المتجر وسأبنيه خطوة بخطوة — وأنت توافق على كل إجراء قبل تنفيذه.");
        headCol.addView(sub);
        head.addView(headCol);
        Button reset = Ui.smallButton(this, "محادثة جديدة", false);
        reset.setOnClickListener(v -> {
            rootResetAgent();
        });
        head.addView(reset);
        root.addView(head);
        root.addView(Ui.spacer(this, 12));

        if (!available) {
            LinearLayout notice = Ui.card(this);
            notice.setBackground(Ui.stroke(Ui.SOFT_GOLD, Ui.GOLD, 14, this));
            notice.addView(Ui.heading(this, "الوكيل غير متاح حالياً"));
            notice.addView(Ui.muted(this, reasonText(reason)));
            root.addView(notice);
        } else {
            JSONArray turns = Json.arr(session, "Turns", "turns");
            if (turns == null || turns.length() == 0) {
                LinearLayout welcome = Ui.card(this);
                welcome.setBackground(Ui.stroke(Ui.SOFT, Ui.ACCENT, 16, this));
                welcome.addView(Ui.heading(this, "ابدأ بوصف متجرك"));
                TextView ex = Ui.body(this,
                        "مثال: «أنشئ متجراً متعدد البائعين لبيع المنتجات الإلكترونية في أبها باسم متجر الريادة، بهوية خضراء».\n\n" +
                        "سأقترح خطة وأدوات قابلة للتطبيق، ولن يُنفَّذ أي تغيير إلا بعد موافقتك.");
                welcome.addView(ex);
                root.addView(welcome);
            } else {
                for (int i = 0; i < turns.length(); i++) {
                    JSONObject turn = turns.optJSONObject(i);
                    if (turn == null) continue;
                    root.addView(buildTurn(turn, available));
                }
            }
        }

        LinearLayout composer = Ui.card(this);
        EditText input = Ui.input(this, "اكتب طلبك للوكيل...", true);
        composer.addView(input);
        composer.addView(Ui.spacer(this, 8));
        Button send = Ui.button(this, "إرسال إلى الوكيل", true);
        send.setEnabled(available);
        composer.addView(send);
        root.addView(composer);

        send.setOnClickListener(v -> {
            String text = input.getText().toString().trim();
            if (text.isEmpty()) { toast("اكتب رسالتك أولاً"); return; }
            JSONObject body = new JSONObject();
            try { body.put("message", text); } catch (Exception ignored) {}
            send.setEnabled(false);
            send.setText("الوكيل يعمل...");
            apiCall(true, "/api/mobile/agent/send", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    input.setText("");
                    JSONObject next = Json.obj(json, "session", "Session");
                    renderAgent(Json.bool(json, true, "available"), "", next);
                }
                @Override public void error(String message) {
                    send.setEnabled(true);
                    send.setText("إرسال إلى الوكيل");
                    toast(message);
                }
            });
        });

        setContent(paddedContent(root));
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
        LinearLayout wrapper = Ui.column(this);
        wrapper.setLayoutParams(Ui.margin(this, 0, 0, 0, 10));

        if (!text.isEmpty()) {
            TextView bubble = new TextView(this);
            bubble.setText(text);
            bubble.setTextSize(15);
            bubble.setLineSpacing(Ui.dp(this, 2), 1f);
            bubble.setTextColor(user ? 0xFFFFFFFF : Ui.INK);
            bubble.setPadding(Ui.dp(this, 14), Ui.dp(this, 10), Ui.dp(this, 14), Ui.dp(this, 10));
            bubble.setBackground(Ui.round(user ? Ui.USER_BUBBLE : 0xFFFFFFFF, 16, this));
            if (!user) bubble.setBackground(Ui.stroke(0xFFFFFFFF, Ui.LINE, 16, this));
            LinearLayout.LayoutParams bp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            if (user) {
                bp.gravity = Gravity.START;
                bp.leftMargin = Ui.dp(this, 36);
            } else {
                bp.gravity = Gravity.END;
                bp.rightMargin = Ui.dp(this, 36);
            }
            bubble.setLayoutParams(bp);
            wrapper.addView(bubble);
        }

        if (tool != null) {
            String id = Json.str(tool, "Id", "id");
            String name = Json.str(tool, "Name", "name");
            String status = Json.str(tool, "Status", "status");
            String result = Json.str(tool, "Result", "result");
            String input = Json.str(tool, "InputJson", "input_json");
            LinearLayout card = Ui.card(this);
            card.setBackground(Ui.stroke(Ui.SOFT_GOLD, Ui.GOLD, 16, this));
            LinearLayout top = Ui.row(this);
            TextView title = Ui.heading(this, "إجراء مقترح: " + toolLabel(name));
            LinearLayout.LayoutParams tp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
            title.setLayoutParams(tp);
            top.addView(title);
            top.addView(Ui.chip(this, statusLabel(status), statusColor(status), 0xFF1F2D27));
            card.addView(top);
            if (!input.isEmpty() && !"{}".equals(input)) {
                TextView in = Ui.muted(this, shorten(input, 260));
                in.setPadding(0, Ui.dp(this, 6), 0, 0);
                card.addView(in);
            }
            if (!result.isEmpty()) {
                TextView res = Ui.body(this, result);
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
            wrapper.addView(card);
        }
        return wrapper;
    }

    private void toolAction(String action, String toolId, Button trigger) {
        JSONObject body = new JSONObject();
        try { body.put("tool_id", toolId); } catch (Exception ignored) {}
        trigger.setEnabled(false);
        toast("apply".equals(action) ? "جارٍ تنفيذ الإجراء..." : "جارٍ رفض الإجراء...");
        apiCall(true, "/api/mobile/agent/" + action, body, new ApiCallback() {
            @Override public void ok(JSONObject json) {
                boolean applied = Json.bool(json, true, "applied");
                if ("apply".equals(action) && !applied) {
                    String msg = Json.str(json, "message");
                    if (!msg.isEmpty()) toast(msg);
                }
                renderAgent(true, "", Json.obj(json, "session", "Session"));
            }
            @Override public void error(String message) {
                trigger.setEnabled(true);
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

    private int statusColor(String status) {
        if ("pending".equalsIgnoreCase(status)) return 0xFFFFF3D6;
        if ("applied".equalsIgnoreCase(status)) return 0xFFDDF5E8;
        if ("error".equalsIgnoreCase(status)) return 0xFFFDE2E1;
        return 0xFFE8EEEA;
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
        LinearLayout headCol = Ui.column(this);
        headCol.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        headCol.addView(Ui.title(this, "متاجري"));
        headCol.addView(Ui.muted(this, "معاينة مباشرة وإعدادات سريعة لهوية كل متجر."));
        head.addView(headCol);
        Button refresh = Ui.smallButton(this, "تحديث", false);
        refresh.setOnClickListener(v -> showStores());
        head.addView(refresh);
        root.addView(head);
        root.addView(Ui.spacer(this, 12));

        if (storesCache == null || storesCache.length() == 0) {
            LinearLayout empty = Ui.card(this);
            empty.addView(Ui.heading(this, "لا توجد متاجر بعد"));
            empty.addView(Ui.body(this, "افتح الوكيل واكتب فكرة متجرك، وسيبني لك متجراً متعدد البائعين جاهزاً للإنتاج."));
            empty.addView(Ui.spacer(this, 10));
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

        LinearLayout top = Ui.row(this);
        TextView title = Ui.heading(this, name.isEmpty() ? slug : name);
        LinearLayout.LayoutParams tp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        title.setLayoutParams(tp);
        top.addView(title);
        top.addView(Ui.chip(this, suspended ? "موقوف" : "نشط",
                suspended ? 0xFFFDE2E1 : 0xFFDDF5E8, suspended ? Ui.DANGER : Ui.PRIMARY));
        card.addView(top);
        card.addView(Ui.muted(this, slug + (city.isEmpty() ? "" : " · " + city)));
        if (!tagline.isEmpty()) {
            TextView tl = Ui.body(this, tagline);
            tl.setPadding(0, Ui.dp(this, 6), 0, 0);
            card.addView(tl);
        }
        card.addView(Ui.spacer(this, 10));
        LinearLayout actions = Ui.row(this);
        Button preview = Ui.smallButton(this, "معاينة الصفحة", true);
        Button settings = Ui.smallButton(this, "الإعدادات السريعة", false);
        LinearLayout.LayoutParams pp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        pp.setMarginEnd(Ui.dp(this, 8));
        preview.setLayoutParams(pp);
        preview.setOnClickListener(v -> {
            String url = Json.str(store, "preview_url");
            if (url.isEmpty()) { toast("رابط المعاينة غير متاح"); return; }
            Intent i = new Intent(this, PreviewActivity.class);
            i.putExtra("url", url);
            i.putExtra("title", name.isEmpty() ? slug : name);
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
        LinearLayout root = Ui.column(this);
        LinearLayout head = Ui.row(this);
        Button back = Ui.smallButton(this, "رجوع", false);
        back.setOnClickListener(v -> {
            if (storesCache != null) renderStores(); else showStores();
        });
        head.addView(back);
        TextView title = Ui.title(this, "الإعدادات السريعة");
        title.setTextSize(20);
        title.setPadding(Ui.dp(this, 10), 0, 0, 0);
        head.addView(title);
        root.addView(head);
        root.addView(Ui.spacer(this, 12));

        LinearLayout form = Ui.card(this);
        form.addView(label("اسم المتجر"));
        EditText name = Ui.input(this, "اسم المتجر", false);
        name.setText(Json.str(store, "name"));
        form.addView(name);
        form.addView(Ui.spacer(this, 10));

        form.addView(label("الوصف المختصر"));
        EditText tagline = Ui.input(this, "جملة تعريفية قصيرة", true);
        tagline.setText(Json.str(store, "tag_line"));
        form.addView(tagline);
        form.addView(Ui.spacer(this, 10));

        form.addView(label("المدينة"));
        EditText city = Ui.input(this, "المدينة", false);
        city.setText(Json.str(store, "city"));
        form.addView(city);
        form.addView(Ui.spacer(this, 10));

        form.addView(label("لون الهوية (مثال #198754)"));
        EditText color = Ui.input(this, "#198754", false);
        String existingColor = Json.str(store, "brand_color");
        color.setText(existingColor.isEmpty() ? "#198754" : existingColor);
        form.addView(color);
        form.addView(Ui.spacer(this, 10));

        form.addView(label("قناة دخول عملاء المتجر"));
        String authChannel = Json.str(store, "auth_channel");
        EditText channel = Ui.input(this, "phone أو email", false);
        channel.setText(authChannel.isEmpty() ? "phone" : authChannel);
        form.addView(channel);
        form.addView(Ui.spacer(this, 10));

        form.addView(label("نمط السلة (mixed أو per_vendor)"));
        String cartMode = Json.str(store, "cart_mode");
        EditText cart = Ui.input(this, "mixed", false);
        cart.setText(cartMode.isEmpty() ? "mixed" : cartMode);
        form.addView(cart);
        form.addView(Ui.spacer(this, 14));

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
                body.put("auth_channel", channel.getText().toString().trim());
                String cm = cart.getText().toString().trim();
                body.put("cart_mode", cm.isEmpty() ? JSONObject.NULL : cm);
            } catch (Exception ignored) {}
            save.setEnabled(false);
            apiCall(true, "/api/mobile/stores/" + slug + "/settings", body, new ApiCallback() {
                @Override public void ok(JSONObject json) {
                    save.setEnabled(true);
                    toast("تم حفظ الإعدادات");
                    showStores();
                }
                @Override public void error(String message) {
                    save.setEnabled(true);
                    toast(message);
                }
            });
        });
        setContent(paddedContent(root));
    }

    private TextView label(String text) {
        TextView t = Ui.muted(this, text);
        t.setTextColor(Ui.INK);
        t.setPadding(0, 0, 0, Ui.dp(this, 5));
        return t;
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
        root.addView(Ui.title(this, "الباقات"));
        root.addView(Ui.spacer(this, 4));
        root.addView(Ui.muted(this, "الدفع داخل التطبيق يتم عبر Google Play. تتجدد الاشتراكات تلقائياً ويمكن إلغاؤها من Google Play."));
        root.addView(Ui.spacer(this, 12));

        if (me != null) {
            LinearLayout current = Ui.card(this);
            current.setBackground(Ui.stroke(Ui.SOFT, Ui.ACCENT, 16, this));
            current.addView(Ui.heading(this, "باقتك الحالية: " + Json.str(me, "plan_label")));
            current.addView(Ui.muted(this, "المتاجر المستخدمة: " + Json.num(me, 0, "stores_used")
                    + " من " + Json.num(me, 0, "stores_limit")));
            current.addView(Ui.muted(this, "الوكيل: " + (Json.bool(me, false, "agent_available") ? "متاح" : "غير متاح")));
            root.addView(current);
        }

        boolean billingReady = Json.bool(payload, false, "billing_ready");
        if (!billingReady) {
            LinearLayout notice = Ui.card(this);
            notice.setBackground(Ui.stroke(Ui.SOFT_GOLD, Ui.GOLD, 14, this));
            notice.addView(Ui.heading(this, "الدفع عبر Google Play قيد التهيئة"));
            notice.addView(Ui.muted(this, "فعّل منتجات الاشتراك في Play Console وأكمل ربط الخادم بحساب الخدمة."));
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
                LinearLayout card = Ui.card(this);
                LinearLayout top = Ui.row(this);
                TextView title = Ui.heading(this, label);
                LinearLayout.LayoutParams tp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
                title.setLayoutParams(tp);
                top.addView(title);
                if (tier.equalsIgnoreCase(currentTier)) top.addView(Ui.chip(this, "الحالية", Ui.SOFT, Ui.PRIMARY));
                card.addView(top);
                TextView priceLine = Ui.body(this, price <= 0 ? "مجاني" : price + " ر.س / شهرياً");
                priceLine.setTypeface(android.graphics.Typeface.DEFAULT_BOLD);
                priceLine.setPadding(0, Ui.dp(this, 4), 0, Ui.dp(this, 4));
                card.addView(priceLine);
                card.addView(Ui.muted(this,
                        "تحليلات: " + Json.num(plan, 0, "analyses_per_month")
                                + " · تعديلات: " + Json.num(plan, 0, "refines_per_month")
                                + " · متاجر: " + Json.num(plan, 0, "stores_max")
                                + (Json.bool(plan, false, "allow_export") ? " · تصدير متاح" : "")));
                if ("google_play".equalsIgnoreCase(channel)) {
                    card.addView(Ui.spacer(this, 10));
                    Button buy = Ui.button(this, "اشترك عبر Google Play", true);
                    boolean enabled = billingReady && ready && productId != null && !productId.isEmpty();
                    buy.setEnabled(enabled);
                    if (!enabled) buy.setText("غير متاح حالياً");
                    buy.setOnClickListener(v -> buyPlan(productId));
                    card.addView(buy);
                    TextView note = Ui.muted(this, "السعر النهائي يظهر في نافذة Google Play قبل تأكيد الدفع.");
                    note.setPadding(0, Ui.dp(this, 6), 0, 0);
                    card.addView(note);
                } else {
                    card.addView(Ui.spacer(this, 8));
                    card.addView(Ui.chip(this, "الباقة المجانية الأساسية", Ui.SOFT, Ui.PRIMARY));
                }
                root.addView(card);
            }
        }
        setContent(paddedContent(root));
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
                    toast("تعذّر فتح نافذة الدفع: " + r.getDebugMessage());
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
        if (tab != TAB_AGENT) {
            selectTab(TAB_AGENT);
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
