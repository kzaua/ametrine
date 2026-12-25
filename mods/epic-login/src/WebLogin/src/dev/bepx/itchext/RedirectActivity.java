package dev.bepx.itchext;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.widget.Toast;

/**
 * 只在清单里注册 eos.xyza7891...://epic/auth 这个回跳 scheme。
 * 被浏览器拉起后：从 URI 里抠出 code，写到 external files/epic_code.txt，然后自己结束。
 * 真正的换票在插件（ItchAccount.dll）里用 PKCE verifier 完成。
 */
public class RedirectActivity extends Activity {
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        String u = "";
        try {
            Intent i = getIntent();
            if (i != null && i.getData() != null) u = i.getData().toString();
        } catch (Throwable t) {
        }
        boolean ok = false;
        try {
            int c = u.indexOf("code=");
            if (c >= 0) {
                String v = u.substring(c + 5);
                int amp = v.indexOf('&');
                if (amp > 0) v = v.substring(0, amp);
                if (v.length() > 8) {
                    java.io.File f = new java.io.File(getExternalFilesDir(null), "epic_code.txt");
                    java.io.FileWriter w = new java.io.FileWriter(f, false);
                    w.write(v);
                    w.close();
                    ok = true;
                }
            }
        } catch (Throwable t) {
        }
        try {
            Toast.makeText(this, ok ? "已拿到 Epic 授权码，正在换票…" : "回调没带 code", Toast.LENGTH_SHORT).show();
        } catch (Throwable t) {
        }
        finish();
    }
}
