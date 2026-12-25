package cn.ametrine.launcher;

import android.content.SharedPreferences;
import android.os.Bundle;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Toast;

import androidx.appcompat.app.AppCompatActivity;

import cn.ametrine.launcher.tools.EpicAuth;

/** Epic 账号登录：WebView 打开授权页，拦截回跳 code，换票并保存用户名。 */
public class EpicLoginActivity extends AppCompatActivity {
    public static final String PREFS = "account";
    public static final String KEY_SECRET = "epic_client_secret";
    public static final String KEY_USERNAME = "username";

    private String verifier;
    private boolean handled = false;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_epic_login);

        WebView web = findViewById(R.id.epic_webview);
        web.getSettings().setJavaScriptEnabled(true);
        verifier = EpicAuth.newVerifier();

        web.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                String url = request.getUrl() == null ? "" : request.getUrl().toString();
                return handleCallback(url);
            }

            @Override
            public boolean shouldOverrideUrlLoading(WebView view, String url) {
                return handleCallback(url);
            }

            @Override
            public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
                String url = request.getUrl() == null ? "" : request.getUrl().toString();
                handleCallback(url);
            }
        });
        web.loadUrl(EpicAuth.buildAuthUrl(verifier));
    }

    private boolean handleCallback(String url) {
        if (handled || url == null) {
            return false;
        }
        // Epic 服务器会把 redirect_uri 小写化，这里必须忽略大小写匹配
        String lower = url.toLowerCase();
        if (!lower.startsWith("eos.") || !lower.contains("://epic/auth")) {
            return false;
        }
        handled = true;
        String code = extractCode(url);
        if (code != null && code.length() > 0) {
            doExchange(code);
        } else {
            Toast.makeText(this, "授权失败", Toast.LENGTH_SHORT).show();
            finish();
        }
        return true;
    }

    private String extractCode(String url) {
        int i = url.indexOf("code=");
        if (i < 0) {
            return null;
        }
        String code = url.substring(i + 5);
        int amp = code.indexOf('&');
        if (amp >= 0) {
            code = code.substring(0, amp);
        }
        return code;
    }

    private void doExchange(String code) {
        SharedPreferences sp = getSharedPreferences(PREFS, MODE_PRIVATE);
        String configured = sp.getString(KEY_SECRET, "");
        final String secret = (configured == null || configured.isEmpty())
                ? EpicAuth.CLIENT_SECRET : configured;
        new Thread(() -> {
            String username = null;
            String err = "登录失败";
            try {
                String idToken = EpicAuth.exchange(code, verifier, secret);
                if (idToken != null) {
                    username = EpicAuth.extractUsername(idToken);
                }
            } catch (Exception e) {
                err = e.getMessage() != null ? e.getMessage() : err;
            }
            final String uname = username;
            final String ferr = err;
            runOnUiThread(() -> {
                if (uname != null && uname.length() > 0) {
                    String shown = uname.length() > 14 ? uname.substring(0, 14) + "…" : uname;
                    sp.edit().putString(KEY_USERNAME, shown).apply();
                    Toast.makeText(this, "登录成功", Toast.LENGTH_SHORT).show();
                } else {
                    Toast.makeText(this, ferr, Toast.LENGTH_LONG).show();
                }
                finish();
            });
        }).start();
    }
}
