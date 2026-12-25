package cn.starripple.launcher.tools;

import android.content.Context;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.InputStream;
import java.util.ArrayList;
import java.util.List;

/** 解析模组目录 JSON（优先内置 assets/mod_catalog.json，后续可扩展远程源）。 */
public final class ModCatalog {
    private ModCatalog() {
    }

    public static List<ModInfo> loadFromAssets(Context context) {
        List<ModInfo> mods = new ArrayList<>();
        try (InputStream is = context.getAssets().open("mod_catalog.json")) {
            byte[] buf = new byte[is.available()];
            int read = is.read(buf);
            if (read > 0) {
                mods = parse(new String(buf, 0, read, "UTF-8"));
            }
        } catch (Exception e) {
            android.util.Log.e("StarRipple", "Failed to load mod catalog", e);
        }
        return mods;
    }

    public static List<ModInfo> parse(String json) throws Exception {
        List<ModInfo> mods = new ArrayList<>();
        JSONObject root = new JSONObject(json);
        JSONArray arr = root.optJSONArray("mods");
        if (arr != null) {
            for (int i = 0; i < arr.length(); i++) {
                JSONObject o = arr.getJSONObject(i);
                mods.add(new ModInfo(
                        o.optString("id"),
                        o.optString("name"),
                        o.optString("author"),
                        o.optString("description"),
                        o.optString("version"),
                        o.optString("downloadUrl"),
                        o.optLong("fileSize"),
                        o.optString("targetPackage"),
                        o.optString("category")
                ));
            }
        }
        return mods;
    }
}
