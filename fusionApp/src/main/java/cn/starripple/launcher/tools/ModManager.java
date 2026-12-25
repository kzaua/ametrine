package cn.starripple.launcher.tools;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;

import java.io.BufferedInputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.zip.ZipEntry;
import java.util.zip.ZipInputStream;

/** 模组下载、解压到 BepInEx/plugins、版本记录。 */
public final class ModManager {
    private static final String TAG = "StarRipple";
    private static final String PREFS = "mod_store";
    private static final String KEY_VERSION_PREFIX = "installed_version_";

    private ModManager() {
    }

    public interface InstallListener {
        void onProgress(long downloaded, long total);

        void onFinished(boolean success, String error);
    }

    private interface ProgressCallback {
        void onProgress(long downloaded, long total);
    }

    public static void install(Context context, ModInfo mod, InstallListener listener) {
        Handler main = new Handler(Looper.getMainLooper());
        new Thread(() -> {
            boolean ok = false;
            String error = "未知错误";
            try {
                File zip = downloadToTemp(context, mod,
                        (d, t) -> main.post(() -> listener.onProgress(d, t)));
                File pluginsDir = getModPluginsDir(context, mod);
                extractZip(zip, pluginsDir);
                if (!zip.delete()) {
                    Log.w(TAG, "Failed to delete temp zip: " + zip.getAbsolutePath());
                }
                markInstalled(context, mod.id, mod.version);
                ok = true;
            } catch (Exception e) {
                Log.e(TAG, "install mod failed: " + mod.id, e);
                error = e.getMessage() != null ? e.getMessage() : e.toString();
            }
            final boolean okF = ok;
            final String errF = error;
            main.post(() -> listener.onFinished(okF, errF));
        }).start();
    }

    private static File getModPluginsDir(Context context, ModInfo mod) {
        File plugins = Utilities.getExternalFusionCoreDirectory(mod.targetPackage, "BepInEx/plugins");
        return new File(plugins, mod.id);
    }

    private static File downloadToTemp(Context context, ModInfo mod, ProgressCallback cb) throws Exception {
        File tmp = new File(context.getCacheDir(),
                "mod_" + mod.id + "_" + System.currentTimeMillis() + ".zip");
        HttpURLConnection conn = null;
        try {
            conn = (HttpURLConnection) new URL(mod.downloadUrl).openConnection();
            conn.setRequestMethod("GET");
            conn.setConnectTimeout(15000);
            conn.setReadTimeout(30000);
            conn.setInstanceFollowRedirects(true);
            int code = conn.getResponseCode();
            if (code < 200 || code >= 300) {
                throw new Exception("HTTP " + code);
            }
            long total = conn.getContentLengthLong();
            byte[] buf = new byte[8192];
            long downloaded = 0;
            long last = 0;
            try (InputStream is = new BufferedInputStream(conn.getInputStream());
                 FileOutputStream fos = new FileOutputStream(tmp)) {
                int n;
                while ((n = is.read(buf)) != -1) {
                    fos.write(buf, 0, n);
                    downloaded += n;
                    long now = System.currentTimeMillis();
                    if (now - last >= 120) {
                        cb.onProgress(downloaded, total);
                        last = now;
                    }
                }
            }
            cb.onProgress(downloaded, total);
            return tmp;
        } finally {
            if (conn != null) {
                conn.disconnect();
            }
        }
    }

    private static void extractZip(File zip, File destDir) throws Exception {
        if (!destDir.exists() && !destDir.mkdirs()) {
            throw new Exception("无法创建目录: " + destDir);
        }
        String destRoot = destDir.getCanonicalPath() + File.separator;
        byte[] buf = new byte[8192];
        try (ZipInputStream zis = new ZipInputStream(new BufferedInputStream(new FileInputStream(zip)))) {
            ZipEntry ze;
            while ((ze = zis.getNextEntry()) != null) {
                String name = ze.getName();
                if (name == null || name.isEmpty()) {
                    continue;
                }
                File out = new File(destRoot, name);
                String canon = out.getCanonicalPath();
                if (!canon.startsWith(destRoot)) {
                    throw new Exception("非法 zip 路径: " + name);
                }
                if (ze.isDirectory()) {
                    out.mkdirs();
                } else {
                    File parent = out.getParentFile();
                    if (parent != null && !parent.exists()) {
                        parent.mkdirs();
                    }
                    try (FileOutputStream fos = new FileOutputStream(out)) {
                        int n;
                        while ((n = zis.read(buf)) != -1) {
                            fos.write(buf, 0, n);
                        }
                    }
                }
                zis.closeEntry();
            }
        }
    }

    public static String getInstalledVersion(Context context, String modId) {
        return prefs(context).getString(KEY_VERSION_PREFIX + modId, null);
    }

    public static void markInstalled(Context context, String modId, String version) {
        prefs(context).edit().putString(KEY_VERSION_PREFIX + modId, version).apply();
    }

    private static SharedPreferences prefs(Context context) {
        return context.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }
}
