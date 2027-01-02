package com.wasayel.app;

import android.app.Activity;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.Insets;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.webkit.JavascriptInterface;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

public class PreviewActivity extends Activity {
    private WebView webView;
    private TextView titleView;
    private LinearLayout bar;
    private LinearLayout errorPanel;
    private String lastUrl;
    private String startHost;
    private boolean failed;

    private static final class BrowserBridge {
        private final PreviewActivity activity;
        BrowserBridge(PreviewActivity activity) { this.activity = activity; }

        @JavascriptInterface
        public void openInChrome(String target) {
            activity.runOnUiThread(() -> activity.openInBrowser(target));
        }
    }

    private void openInBrowser(String target) {
        if (target == null || target.isEmpty()) target = lastUrl != null ? lastUrl : "";
        Uri uri;
        try { uri = Uri.parse(target); } catch (Exception e) { return; }
        String scheme = uri.getScheme();
        String host = uri.getHost();
        if (scheme == null || host == null) return;
        if (!"https".equalsIgnoreCase(scheme) && !"http".equalsIgnoreCase(scheme)) return;
        String currentHost = null;
        if (lastUrl != null && !lastUrl.isEmpty()) {
            try { currentHost = Uri.parse(lastUrl).getHost(); } catch (Exception ignored) {}
        }
        if (!host.equalsIgnoreCase(startHost) && !host.equalsIgnoreCase(currentHost)) return;

        Intent chrome = new Intent(Intent.ACTION_VIEW, uri);
        chrome.setPackage("com.android.chrome");
        try {
            startActivity(chrome);
            Toast.makeText(this, "اِختَر «تَثبيت التَّطبيق» مِن قائِمَة Chrome أَو أَيقونَة التَّثبيت في شَريطِ العُنوان", Toast.LENGTH_LONG).show();
            return;
        } catch (Exception ignored) {}
        try {
            Intent any = new Intent(Intent.ACTION_VIEW, uri);
            startActivity(Intent.createChooser(any, "اِفتَح المَتجَرَ في Chrome"));
            Toast.makeText(this, "اِختَر Chrome ثُمَّ «تَثبيت التَّطبيق» مِن قائِمَة ⋮", Toast.LENGTH_LONG).show();
        } catch (Exception ignored) {}
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().getDecorView().setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        String url = getIntent().getStringExtra("url");
        String title = getIntent().getStringExtra("title");
        if (url == null || url.isEmpty()) {
            finish();
            return;
        }
        try { startHost = Uri.parse(url).getHost(); } catch (Exception ignored) {}
        styleBars();

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(Color.WHITE);

        bar = Ui.row(this);
        bar.setBackgroundColor(Ui.PRIMARY_700);
        bar.setPadding(Ui.dp(this, 10), Ui.dp(this, 10), Ui.dp(this, 10), Ui.dp(this, 10));
        Button back = Ui.headerButton(this, "رجوع");
        back.setOnClickListener(v -> finish());
        bar.addView(back);

        titleView = new TextView(this);
        titleView.setText(title == null || title.isEmpty() ? "معاينة المتجر" : title);
        titleView.setTextColor(Color.WHITE);
        titleView.setTextSize(15);
        titleView.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        titleView.setIncludeFontPadding(false);
        titleView.setGravity(Gravity.CENTER);
        titleView.setMaxLines(1);
        titleView.setEllipsize(TextUtils.TruncateAt.END);
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        tlp.setMargins(Ui.dp(this, 8), 0, Ui.dp(this, 8), 0);
        titleView.setLayoutParams(tlp);
        bar.addView(titleView);

        Button refresh = Ui.headerButton(this, "تحديث");
        refresh.setOnClickListener(v -> { failed = false; showWeb(); webView.reload(); });
        bar.addView(refresh);

        Button external = Ui.headerButton(this, "تثبيت");
        external.setOnClickListener(v -> {
            String target = lastUrl != null && !lastUrl.isEmpty() ? lastUrl : url;
            openInBrowser(target);
        });
        bar.addView(external);
        root.addView(bar);

        FrameLayout webBox = new FrameLayout(this);
        webBox.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));

        webView = new WebView(this);
        webView.setBackgroundColor(Color.WHITE);
        webView.setLayoutParams(new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        WebSettings settings = webView.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(true);
        settings.setLoadWithOverviewMode(true);
        settings.setUseWideViewPort(true);
        settings.setSupportZoom(true);
        settings.setBuiltInZoomControls(true);
        settings.setDisplayZoomControls(false);
        settings.setLayoutAlgorithm(WebSettings.LayoutAlgorithm.TEXT_AUTOSIZING);
        webView.addJavascriptInterface(new BrowserBridge(this), "WasayelApp");
        webView.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                return false;
            }

            @Override
            public void onPageStarted(WebView view, String address, Bitmap favicon) {
                failed = false;
                if (address != null && !address.startsWith("about:")) lastUrl = address;
            }

            @Override
            public void onPageFinished(WebView view, String address) {
                if (!failed) showWeb();
            }

            @Override
            public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
                if (request != null && request.isForMainFrame()) showLoadError();
            }

            @Override
            public void onReceivedHttpError(WebView view, WebResourceRequest request, WebResourceResponse errorResponse) {
                if (request != null && request.isForMainFrame()) showLoadError();
            }
        });
        webView.setWebChromeClient(new WebChromeClient() {
            @Override
            public void onReceivedTitle(WebView view, String newTitle) {
                if (newTitle != null && !newTitle.isEmpty() && errorPanel.getVisibility() != View.VISIBLE)
                    titleView.setText(newTitle);
            }
        });
        lastUrl = url;

        errorPanel = new LinearLayout(this);
        errorPanel.setOrientation(LinearLayout.VERTICAL);
        errorPanel.setGravity(Gravity.CENTER);
        errorPanel.setBackgroundColor(Color.WHITE);
        errorPanel.setPadding(Ui.dp(this, 24), Ui.dp(this, 24), Ui.dp(this, 24), Ui.dp(this, 24));
        errorPanel.setVisibility(View.GONE);
        LinearLayout.LayoutParams epLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT);
        errorPanel.setLayoutParams(epLp);

        TextView errTitle = new TextView(this);
        errTitle.setText("تعذّر فتح الصفحة");
        errTitle.setTextColor(Ui.INK);
        errTitle.setTextSize(19);
        errTitle.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        errTitle.setGravity(Gravity.CENTER);
        errorPanel.addView(errTitle);

        TextView errBody = new TextView(this);
        errBody.setText(ErrorText.LOAD_FAILED);
        errBody.setTextColor(Ui.MUTED);
        errBody.setTextSize(14);
        errBody.setGravity(Gravity.CENTER);
        errBody.setPadding(0, Ui.dp(this, 10), 0, Ui.dp(this, 16));
        errorPanel.addView(errBody);

        Button retry = Ui.button(this, "إعادة المحاولة", true);
        retry.setOnClickListener(v -> {
            failed = false;
            showWeb();
            String target = lastUrl != null && !lastUrl.isEmpty() ? lastUrl : url;
            webView.loadUrl(target);
        });
        errorPanel.addView(retry);

        webBox.addView(webView);
        webBox.addView(errorPanel);
        root.addView(webBox);
        webView.loadUrl(url);

        root.setOnApplyWindowInsetsListener((v, insets) -> {
            int top;
            int bottom;
            int ime = 0;
            if (Build.VERSION.SDK_INT >= 30) {
                Insets bars = insets.getInsets(WindowInsets.Type.systemBars());
                top = bars.top;
                bottom = bars.bottom;
                ime = insets.getInsets(WindowInsets.Type.ime()).bottom;
            } else {
                top = insets.getSystemWindowInsetTop();
                bottom = insets.getSystemWindowInsetBottom();
                if (bottom > Ui.dp(this, 120)) ime = bottom;
            }
            bar.setPadding(Ui.dp(this, 10), Ui.dp(this, 10) + top, Ui.dp(this, 10), Ui.dp(this, 10));
            v.setPadding(0, 0, 0, Math.max(bottom, ime));
            return insets;
        });
        root.requestApplyInsets();
        setContentView(root);
    }

    private void showWeb() {
        if (webView != null) webView.setVisibility(View.VISIBLE);
        if (errorPanel != null) errorPanel.setVisibility(View.GONE);
    }

    private void showLoadError() {
        failed = true;
        if (webView != null) webView.setVisibility(View.GONE);
        if (errorPanel != null) errorPanel.setVisibility(View.VISIBLE);
    }

    private void styleBars() {
        Window w = getWindow();
        if (Build.VERSION.SDK_INT >= 30) {
            w.setDecorFitsSystemWindows(false);
            WindowInsetsController ctrl = w.getInsetsController();
            if (ctrl != null) {
                int mask = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS
                        | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
                ctrl.setSystemBarsAppearance(WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS, mask);
            }
        } else {
            int flags = View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                    | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                    | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION;
            if (Build.VERSION.SDK_INT >= 26) flags |= View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR;
            w.getDecorView().setSystemUiVisibility(flags);
        }
        w.setStatusBarColor(Color.TRANSPARENT);
        w.setNavigationBarColor(Color.TRANSPARENT);
        if (Build.VERSION.SDK_INT >= 29) w.setNavigationBarContrastEnforced(false);
    }

    @Override
    public void onContentChanged() {
        super.onContentChanged();
        styleBars();
    }

    @Override
    public void onBackPressed() {
        if (webView != null && webView.canGoBack()) webView.goBack();
        else super.onBackPressed();
    }

    @Override
    protected void onDestroy() {
        if (webView != null) {
            webView.destroy();
            webView = null;
        }
        super.onDestroy();
    }
}
