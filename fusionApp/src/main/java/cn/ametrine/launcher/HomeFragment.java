package cn.ametrine.launcher;

import android.content.Intent;
import android.content.SharedPreferences;
import android.os.Bundle;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.ImageButton;
import android.widget.ListView;
import android.widget.TextView;

import androidx.annotation.NonNull;
import androidx.annotation.Nullable;
import androidx.fragment.app.Fragment;

import java.io.File;
import java.util.ArrayList;
import java.util.List;

import cn.ametrine.launcher.tools.Utilities;

/** 首页：左上角账号登录 + 本地 mod 文件列表（蓝色火箭启动）。 */
public class HomeFragment extends Fragment {
    private static final String AMONG_US_PACKAGE = "com.innersloth.spacemafia";

    @Nullable
    @Override
    public View onCreateView(@NonNull LayoutInflater inflater, @Nullable ViewGroup container,
                             @Nullable Bundle savedInstanceState) {
        View v = inflater.inflate(R.layout.fragment_home, container, false);

        // 左上角账号登录
        TextView account = v.findViewById(R.id.home_account);
        updateAccount(account);
        account.setOnClickListener(btn -> {
            Intent intent = new Intent(getContext(), EpicLoginActivity.class);
            startActivity(intent);
        });

        // 本地 mod 文件列表
        List<File> mods = scanModFiles();
        ListView list = v.findViewById(R.id.home_mod_list);
        TextView empty = v.findViewById(R.id.home_empty);
        list.setEmptyView(empty);

        ArrayAdapter<File> adapter = new ArrayAdapter<File>(requireContext(), R.layout.item_mod_file, mods) {
            @NonNull
            @Override
            public View getView(int position, View convertView, @NonNull ViewGroup parent) {
                if (convertView == null) {
                    convertView = LayoutInflater.from(getContext())
                            .inflate(R.layout.item_mod_file, parent, false);
                }
                File f = getItem(position);
                if (f == null) {
                    return convertView;
                }
                TextView name = convertView.findViewById(R.id.mod_file_name);
                TextView size = convertView.findViewById(R.id.mod_file_size);
                ImageButton launch = convertView.findViewById(R.id.mod_file_launch);

                name.setText(f.getName());
                size.setText(formatSize(f.length()));

                launch.setOnClickListener(btn -> {
                    if (getActivity() instanceof SelectorActivity) {
                        ((SelectorActivity) getActivity()).onLaunchClicked();
                    }
                });
                return convertView;
            }
        };
        list.setAdapter(adapter);
        return v;
    }

    @Override
    public void onResume() {
        super.onResume();
        View v = getView();
        if (v != null) {
            TextView account = v.findViewById(R.id.home_account);
            if (account != null) {
                updateAccount(account);
            }
        }
    }

    private void updateAccount(TextView account) {
        SharedPreferences sp = requireContext().getSharedPreferences(EpicLoginActivity.PREFS, 0);
        String name = sp.getString(EpicLoginActivity.KEY_USERNAME, null);
        account.setText(name == null ? getString(R.string.account_not_logged_in) : name);
    }

    private List<File> scanModFiles() {
        File dir = Utilities.getExternalFusionCoreDirectory(AMONG_US_PACKAGE, "BepInEx/plugins");
        List<File> files = new ArrayList<>();
        File[] children = dir.listFiles();
        if (children != null) {
            for (File f : children) {
                if (f.isFile() && f.getName().toLowerCase().endsWith(".dll")) {
                    files.add(f);
                }
            }
        }
        return files;
    }

    private String formatSize(long bytes) {
        if (bytes < 1024) {
            return bytes + " B";
        }
        if (bytes < 1024 * 1024) {
            return String.format("%.1f KB", bytes / 1024.0);
        }
        return String.format("%.1f MB", bytes / 1024.0 / 1024.0);
    }
}
