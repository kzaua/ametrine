package cn.ametrine.launcher.tools;

import android.util.Base64;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.SecureRandom;

/** Epic 账号 OAuth（PKCE）：生成授权 URL、换票、解析用户名。仅 HTTP，不依赖游戏内 EOS。 */
public final class EpicAuth {
    public static final String CLIENT_ID = "xyza7891qtrmoYLr86we6DlfCA1RRsp8";
    public static final String CLIENT_SECRET = "nGThQanzvthA2HPaARXe/xutzsKyx5WJveNkBx44ti4";
    public static final String REDIRECT = "eos.xyza7891qtrmoYLr86we6DlfCA1RRsp8://epic/auth";
    private static final String TOKEN_URL = "https://api.epicgames.dev/epic/oauth/v2/token";

    private EpicAuth() {
    }

    public static String newVerifier() {
        byte[] b = new byte[48];
        new SecureRandom().nextBytes(b);
        return b64url(b);
    }

    public static String challenge(String verifier) {
        try {
            MessageDigest md = MessageDigest.getInstance("SHA-256");
            return b64url(md.digest(verifier.getBytes(StandardCharsets.US_ASCII)));
        } catch (Exception e) {
            return "";
        }
    }

    private static String b64url(byte[] b) {
        return Base64.encodeToString(b, Base64.URL_SAFE | Base64.NO_WRAP | Base64.NO_PADDING);
    }

    public static String buildAuthUrl(String verifier) {
        // 无 PKCE 模式：与游戏内 ItchAccount 的空 verifier 换票对得上
        return "https://epicgames.com/id/authorize?client_id=" + CLIENT_ID
                + "&response_type=code&scope=basic_profile%20offline_access%20openid"
                + "&redirect_uri=" + enc(REDIRECT)
                + "&display=popup&prompt=login";
    }

    private static String enc(String s) {
        try {
            return URLEncoder.encode(s, "UTF-8");
        } catch (Exception e) {
            return s;
        }
    }

    /** 用授权码换票，返回完整响应体（JSON）。clientSecret 是游戏 EOS 应用的密钥。 */
    public static String exchangeRaw(String code, String verifier, String clientSecret) throws Exception {
        String body = "grant_type=authorization_code"
                + "&code=" + enc(code)
                + "&redirect_uri=" + enc(REDIRECT)
                + "&client_id=" + enc(CLIENT_ID);
        HttpURLConnection conn = (HttpURLConnection) new URL(TOKEN_URL).openConnection();
        conn.setRequestMethod("POST");
        conn.setDoOutput(true);
        conn.setConnectTimeout(15000);
        conn.setReadTimeout(30000);
        conn.setRequestProperty("Content-Type", "application/x-www-form-urlencoded");
        String basic = CLIENT_ID + ":" + clientSecret;
        conn.setRequestProperty("Authorization", "Basic "
                + Base64.encodeToString(basic.getBytes(StandardCharsets.US_ASCII), Base64.NO_WRAP));
        try (OutputStream os = conn.getOutputStream()) {
            os.write(body.getBytes(StandardCharsets.UTF_8));
        }
        int code2 = conn.getResponseCode();
        String resp = readAll(conn);
        conn.disconnect();
        if (code2 < 200 || code2 >= 300) {
            throw new Exception("HTTP " + code2 + " " + resp);
        }
        return resp;
    }

    /** 用授权码换 id_token。 */
    public static String exchange(String code, String verifier, String clientSecret) throws Exception {
        String resp = exchangeRaw(code, verifier, clientSecret);
        JSONObject j = new JSONObject(resp);
        return j.optString("id_token", null);
    }

    /** 从 id_token 解析用户标识（优先 displayName，其次 Epic account id）。 */
    public static String extractUsername(String idToken) {
        try {
            String[] parts = idToken.split("\\.");
            if (parts.length < 2) {
                return null;
            }
            String payload = new String(
                    Base64.decode(parts[1], Base64.URL_SAFE), StandardCharsets.UTF_8);
            JSONObject j = new JSONObject(payload);
            if (j.has("sub") && j.getString("sub").length() > 0) {
                return j.getString("sub");
            }
        } catch (Exception ignored) {
        }
        return null;
    }

    private static String readAll(HttpURLConnection conn) throws Exception {
        InputStream is = conn.getResponseCode() < 400 ? conn.getInputStream() : conn.getErrorStream();
        if (is == null) {
            return "";
        }
        ByteArrayOutputStream bos = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        int n;
        while ((n = is.read(buf)) != -1) {
            bos.write(buf, 0, n);
        }
        return bos.toString("UTF-8");
    }
}
