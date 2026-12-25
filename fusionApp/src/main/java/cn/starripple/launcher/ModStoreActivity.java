package cn.starripple.launcher;

import android.os.Bundle;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.ListView;
import android.widget.ProgressBar;
import android.widget.TextView;
import android.widget.Toast;

import androidx.annotation.NonNull;
import androidx.appcompat.app.AppCompatActivity;

import java.util.List;

import cn.starripple.launcher.tools.ModCatalog;
import cn.starripple.launcher.tools.ModInfo;
import cn.starripple.launcher.tools.ModManager;
import cn.starripple.launcher.tools.Utilities;

/** 模组商店：列出可用模组，一键下载并安装到对应游戏的 BepInEx/plugins。 */
public class ModStoreActivity extends AppCompatActivity {
    private List<ModInfo> mods;
    private ArrayAdapter<ModInfo> adapter;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_mod_store);

        View root = findViewById(R.id.modstore_root);
        Utilities.applyWindowInsets(root, Math.round(getResources().getDisplayMetrics().density * 16f));

        findViewById(R.id.modstore_back).setOnClickListener(v -> finish());

        mods = ModCatalog.loadFromAssets(this);
        ListView list = findViewById(R.id.modstore_list);
        TextView empty = findViewById(R.id.modstore_empty);
        list.setEmptyView(empty);

        adapter = new ArrayAdapter<ModInfo>(this, R.layout.item_mod, mods) {
            @NonNull
            @Override
            public View getView(int position, View convertView, @NonNull ViewGroup parent) {
                if (convertView == null) {
                    convertView = LayoutInflater.from(getContext())
                            .inflate(R.layout.item_mod, parent, false);
                }
                ModInfo mod = getItem(position);
                if (mod == null) {
                    return convertView;
                }

                TextView name = convertView.findViewById(R.id.mod_name);
                TextView meta = convertView.findViewById(R.id.mod_meta);
                TextView desc = convertView.findViewById(R.id.mod_desc);
                Button action = convertView.findViewById(R.id.mod_action);
                ProgressBar progress = convertView.findViewById(R.id.mod_progress);

                name.setText(mod.name);
                StringBuilder metaText = new StringBuilder();
                if (mod.author != null && !mod.author.isEmpty()) {
                    metaText.append(mod.author).append(" · ");
                }
                metaText.append("v").append(mod.version).append(" · ").append(mod.targetPackage);
                meta.setText(metaText);
                desc.setText(mod.description);

                String installed = ModManager.getInstalledVersion(getContext(), mod.id);
                boolean hasUpdate = installed != null && !installed.equals(mod.version);

                progress.setVisibility(View.GONE);
                if (installed != null && !hasUpdate) {
                    action.setText(R.string.mod_action_installed);
                    action.setEnabled(false);
                } else {
                    action.setText(hasUpdate ? R.string.mod_action_update : R.string.mod_action_install);
                    action.setEnabled(true);
                }

                action.setOnClickListener(v -> {
                    action.setEnabled(false);
                    action.setText(R.string.mod_action_installing);
                    progress.setVisibility(View.VISIBLE);
                    progress.setIndeterminate(true);
                    ModManager.install(getContext(), mod, new ModManager.InstallListener() {
                        @Override
                        public void onProgress(long downloaded, long total) {
                            if (total > 0) {
                                progress.setIndeterminate(false);
                                progress.setMax(100);
                                progress.setProgress((int) (downloaded * 100 / total));
                            }
                        }

                        @Override
                        public void onFinished(boolean success, String error) {
                            if (success) {
                                Toast.makeText(getContext(), R.string.mod_install_success,
                                        Toast.LENGTH_SHORT).show();
                            } else {
                                Toast.makeText(getContext(),
                                        getString(R.string.mod_install_failed, error),
                                        Toast.LENGTH_LONG).show();
                            }
                            notifyDataSetChanged();
                        }
                    });
                });

                return convertView;
            }
        };
        list.setAdapter(adapter);
    }
}
