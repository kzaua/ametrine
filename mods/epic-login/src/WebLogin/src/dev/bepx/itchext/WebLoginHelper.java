package dev.bepx.itchext;

import android.app.Activity;
import android.app.Dialog;
import java.io.File;
import java.io.FileWriter;
import android.graphics.Bitmap;
import android.os.Handler;
import android.os.Looper;
import android.view.ViewGroup;
import android.webkit.WebResourceRequest;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.webkit.WebChromeClient;
import android.webkit.ConsoleMessage;
import android.webkit.CookieManager;
import android.webkit.ValueCallback;
import android.widget.FrameLayout;

public class WebLoginHelper {
    private static Dialog container;
    private static WebView webView;

    public static volatile String token = "";
    public static volatile String error = "";
    public static volatile String lastUrl = "";
    public static volatile String code = "";
    public static volatile boolean closed = true;
    public static Activity sAct;

    private static Handler main() {
        return new Handler(Looper.getMainLooper());
    }

    private static void dbg(String s) {
        try {
            File f = new File(act0.getExternalFilesDir(null), "BepInEx/webdbg.txt");
            FileWriter w = new FileWriter(f, true);
            w.write(s + "\n");
            w.close();
        } catch (Throwable t) {
        }
    }

    private static Activity act0;

    private static int dp(Activity a, int v) {
        try {
            return Math.round(v * a.getResources().getDisplayMetrics().density);
        } catch (Throwable t) {
            return v * 3;
        }
    }

    public static void show(final Activity act, final String url) {
        sAct = act;
        act0 = act;
        dbg("show " + url);
        token = "";
        error = "";
        lastUrl = "";
        code = "";
        Runnable body = new Runnable() {
            public void run() {
                try {
                    if (container != null) {
                        return;
                    }
                    try { WebView.setWebContentsDebuggingEnabled(true); } catch (Throwable t) {}
                    webView = new WebView(act);
                    webView.getSettings().setJavaScriptEnabled(true);
                    webView.getSettings().setDomStorageEnabled(true);
                    webView.getSettings().setDatabaseEnabled(true);
                    webView.getSettings().setSupportMultipleWindows(false);
                    webView.getSettings().setJavaScriptCanOpenWindowsAutomatically(false);
                    try { CookieManager.getInstance().setAcceptThirdPartyCookies(webView, true); } catch (Throwable t) {}
                    webView.setWebChromeClient(new WebChromeClient() {
                        @Override
                        public boolean onConsoleMessage(ConsoleMessage m) {
                            if (m != null) {
                                dbg("CONSOLE " + m.messageLevel() + " " + m.message() + " @" + m.sourceId() + ":" + m.lineNumber());
                            }
                            return true;
                        }
                    });
                    // 不再伪造 UA：Cloudflare 会比对 UA 与 Sec-CH-UA，伪造会卡在挑战页

                    webView.setWebViewClient(new WebViewClient() {
                        @Override
                        public void onPageStarted(WebView v, String u, Bitmap f) {
                            handle(u);
                        }

                        @Override
                        public void onPageFinished(WebView v, String u) {
                            handle(u);
                            try {
                                v.evaluateJavascript(
                                    "(function(){try{var t=document.body?document.body.innerText:'';return location.href+' || '+t.replace(/[\\r\\n\\t]+/g,' ').slice(0,260);}catch(e){return 'JSERR '+e}})()",
                                    new ValueCallback<String>() {
                                        public void onReceiveValue(String r) { dbg("JS " + r); }
                                    });
                            } catch (Throwable t) {}
                        }

                        @Override
                        public void onReceivedError(WebView v, WebResourceRequest r, android.webkit.WebResourceError e) {
                            if (r != null && r.isForMainFrame()) {
                                dbg("ERRMAIN " + e.getErrorCode() + " " + e.getDescription() + " " + r.getUrl());
                            }
                        }

                        @Override
                        public void onReceivedHttpError(WebView v, WebResourceRequest r, android.webkit.WebResourceResponse resp) {
                            if (r != null && r.isForMainFrame()) {
                                dbg("HTTPERR " + resp.getStatusCode() + " " + r.getUrl());
                            }
                        }

                        @Override
                        public void onReceivedSslError(WebView v, android.webkit.SslErrorHandler h, android.net.http.SslError e) {
                            dbg("SSLERR " + (e == null ? "?" : e.getPrimaryError()) + " " + (e == null ? "" : e.getUrl()));
                            h.cancel();
                        }

                        @Override
                        public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) {
                            String u = r == null || r.getUrl() == null ? null : r.getUrl().toString();
                            handle(u);
                            if (u != null && (u.startsWith("http://127.0.0.1:") || u.startsWith("eos."))) {
                                dbg("INTERCEPT " + u);
                                return true;
                            }
                            return false;
                        }

                        @Override
                        public boolean shouldOverrideUrlLoading(WebView v, String u) {
                            handle(u);
                            if (u != null && (u.startsWith("http://127.0.0.1:") || u.startsWith("eos."))) {
                                dbg("INTERCEPT " + u);
                                return true;
                            }
                            return false;
                        }
                    });

                    container = new Dialog(act, android.R.style.Theme_Black_NoTitleBar_Fullscreen);
                    FrameLayout root = new FrameLayout(act);
                    root.setBackgroundColor(0xFF0B0F14);

                    android.widget.LinearLayout bar = new android.widget.LinearLayout(act);
                    bar.setOrientation(android.widget.LinearLayout.HORIZONTAL);
                    bar.setBackgroundColor(0xFF18222E);
                    bar.setGravity(android.view.Gravity.CENTER_VERTICAL);
                    int pad = dp(act, 10);
                    bar.setPadding(pad, dp(act, 6), pad, dp(act, 6));

                    android.widget.TextView title = new android.widget.TextView(act);
                    title.setText("Epic 账号登录");
                    title.setTextColor(0xFFFFFFFF);
                    title.setTextSize(16f);
                    android.widget.LinearLayout.LayoutParams tlp =
                        new android.widget.LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
                    bar.addView(title, tlp);

                    android.widget.Button reload = new android.widget.Button(act);
                    reload.setText("刷新");
                    reload.setAllCaps(false);
                    reload.setOnClickListener(new android.view.View.OnClickListener() {
                        public void onClick(android.view.View v) {
                            try { if (webView != null) webView.reload(); } catch (Throwable t) {}
                        }
                    });
                    bar.addView(reload, new android.widget.LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));

                    android.widget.Button closeBtn = new android.widget.Button(act);
                    closeBtn.setText("关闭");
                    closeBtn.setAllCaps(false);
                    closeBtn.setOnClickListener(new android.view.View.OnClickListener() {
                        public void onClick(android.view.View v) { close(); }
                    });
                    bar.addView(closeBtn, new android.widget.LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));

                    root.addView(bar, new FrameLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, dp(act, 52), android.view.Gravity.TOP));

                    FrameLayout.LayoutParams wlp = new FrameLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT);
                    wlp.topMargin = dp(act, 52);
                    root.addView(webView, wlp);

                    container.setContentView(root);
                    container.setCancelable(false);
                    container.setOnKeyListener(new android.content.DialogInterface.OnKeyListener() {
                        public boolean onKey(android.content.DialogInterface d, int keyCode, android.view.KeyEvent e) {
                            if (keyCode == android.view.KeyEvent.KEYCODE_BACK && e.getAction() == android.view.KeyEvent.ACTION_UP) {
                                close();
                                return true;
                            }
                            return false;
                        }
                    });
                    container.show();
                    try {
                        android.view.Window w = container.getWindow();
                        if (w != null) {
                            w.setLayout(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT);
                            w.setBackgroundDrawable(new android.graphics.drawable.ColorDrawable(0xFF0B0F14));
                            w.setDimAmount(1f);
                            w.addFlags(android.view.WindowManager.LayoutParams.FLAG_FULLSCREEN
                                    | android.view.WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS);
                        }
                    } catch (Throwable t) { dbg("WINERR " + t); }
                    dbg("dialog shown");
                    webView.loadUrl(url);
                    dbg("loadUrl ok");
                    closed = false;
                } catch (Throwable t) {
                    error = "show:" + t;
                    dbg("ERR " + t);
                }
            }
        };
        if (Looper.myLooper() == Looper.getMainLooper()) {
            dbg("inline run");
            body.run();
        } else {
            dbg("post to main");
            main().post(body);
        }
    }

    private static void handle(String u) {
        if (u == null) {
            return;
        }
        lastUrl = u;
        if (u.startsWith("eos.") && code.length() == 0) {
            int c = u.indexOf("code=");
            if (c >= 0) {
                String v = u.substring(c + 5);
                int amp = v.indexOf('&');
                if (amp > 0) {
                    v = v.substring(0, amp);
                }
                code = v;
                try { java.io.File cf = new java.io.File(sAct.getExternalFilesDir(null), "epic_code.txt"); java.io.FileWriter fw = new java.io.FileWriter(cf, false); fw.write(v); fw.close(); dbg("CODEWRITE " + v); } catch (Throwable t) { dbg("CODEWRITEERR " + t); }
            }
        }
        int i = u.indexOf("access_token=");
        if (i >= 0) {
            String t = u.substring(i + "access_token=".length());
            int amp = t.indexOf('&');
            if (amp > 0) {
                t = t.substring(0, amp);
            }
            token = t;
        }
    }

    public static String pollToken() {
        return token;
    }

    public static String pollError() {
        return error;
    }

    public static String pollUrl() {
        return lastUrl;
    }

    public static String pollCode() {
        return code;
    }

    public static volatile String tokJson = "";

    public static void exchange(final String code, final String verifier, final String clientId, final String secret) {
        new Thread(new Runnable() {
            public void run() {
                String out;
                try {
                    String redirect = "eos.xyza7891qtrmoYLr86we6DlfCA1RRsp8://epic/auth";
                    String form = "grant_type=authorization_code"
                        + "&code=" + java.net.URLEncoder.encode(code, "UTF-8")
                        + "&redirect_uri=" + java.net.URLEncoder.encode(redirect, "UTF-8")
                        + "&client_id=" + java.net.URLEncoder.encode(clientId, "UTF-8")
                        + "&code_verifier=" + java.net.URLEncoder.encode(verifier, "UTF-8");
                    java.net.HttpURLConnection c = (java.net.HttpURLConnection) new java.net.URL("https://api.epicgames.dev/epic/oauth/v2/token").openConnection(java.net.Proxy.NO_PROXY);
                    c.setRequestMethod("POST");
                    c.setConnectTimeout(20000);
                    c.setReadTimeout(20000);
                    c.setDoOutput(true);
                    c.setRequestProperty("Content-Type", "application/x-www-form-urlencoded");
                    String basic = android.util.Base64.encodeToString((clientId + ":" + secret).getBytes("UTF-8"), android.util.Base64.NO_WRAP);
                    c.setRequestProperty("Authorization", "Basic " + basic);
                    byte[] body = form.getBytes("UTF-8");
                    c.setFixedLengthStreamingMode(body.length);
                    java.io.OutputStream os = c.getOutputStream();
                    os.write(body);
                    os.flush();
                    os.close();
                    int rc = c.getResponseCode();
                    java.io.InputStream is = rc >= 400 ? c.getErrorStream() : c.getInputStream();
                    java.io.ByteArrayOutputStream bo = new java.io.ByteArrayOutputStream();
                    byte[] buf = new byte[8192];
                    int n;
                    while (is != null && (n = is.read(buf)) > 0) bo.write(buf, 0, n);
                    if (is != null) is.close();
                    out = rc + "|" + bo.toString("UTF-8");
                    dbg("TOKEN " + rc + " len=" + bo.size());
                } catch (Throwable t) {
                    out = "0|" + t;
                    dbg("TOKENERR " + t);
                }
                tokJson = out;
                try {
                    java.io.File tf = new java.io.File(sAct.getExternalFilesDir(null), "epic_token.txt");
                    java.io.FileWriter fw = new java.io.FileWriter(tf, false);
                    fw.write(out);
                    fw.close();
                } catch (Throwable t2) { dbg("TOKENFILEERR " + t2); }
            }
        }).start();
    }

    public static String pollTokenJson() {
        return tokJson;
    }

    public static void close() {
        Runnable body = new Runnable() {
            public void run() {
                try {
                    if (container != null) {
                        container.dismiss();
                    }
                } catch (Throwable t) {
                }
                container = null;
                webView = null;
                closed = true;
            }
        };
        if (Looper.myLooper() == Looper.getMainLooper()) {
            body.run();
        } else {
            main().post(body);
        }
    }
}


