package cn.ametrine.launcher;

import android.content.SharedPreferences;
import android.os.Bundle;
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

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_epic_login);

        WebView web = findViewById(R.id.epic_webview);
        web.getSettings().setJavaScriptEnabled(true);
        verifier = EpicAuth.newVerifier();

        web.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView view, String url) {
                if (url.startsWith(EpicAuth.REDIRECT)) {
                    String code = extractCode(url);
                    if (code != null) {
                        doExchange(code);
                    } else {
                        Toast.makeText(EpicLoginActivity.this, "授权失败", Toast.LENGTH_SHORT).show();
                        finish();
                    }
                    return true;
                }
                return false;
            }
        });
        web.loadUrl(EpicAuth.buildAuthUrl(verifier));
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
