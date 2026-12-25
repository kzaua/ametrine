package cn.ametrine.launcher;

import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.graphics.drawable.Drawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.os.Handler;
import android.provider.Settings;
import android.util.Log;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.ImageButton;
import android.widget.ImageView;
import android.widget.ListView;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.annotation.NonNull;
import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;
import androidx.fragment.app.Fragment;

import com.google.android.material.bottomnavigation.BottomNavigationView;

import java.io.File;
import java.io.InputStream;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.zip.ZipFile;

import cn.ametrine.launcher.tools.CrashDetector;
import cn.ametrine.launcher.tools.GlobalMetadata;
import cn.ametrine.launcher.tools.Utilities;

public class SelectorActivity extends AppCompatActivity {
    private static final String TAG = "Ametrine";
    private static final int REQUEST_MANAGE_EXTERNAL_STORAGE = 1001;
    private static final String[] UNITY_ABIS = {"arm64-v8a", "armeabi-v7a", "x86_64", "x86"};
    private static final String AMONG_US_PACKAGE = "com.innersloth.spacemafia";

    private String pendingLaunchPackage;
    private String pendingMetadataPackage;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_selector);

        View root = findViewById(R.id.selector_root);
        int basePadding = Math.round(getResources().getDisplayMetrics().density * 16f);
        Utilities.applyWindowInsets(root, basePadding);

        BottomNavigationView nav = findViewById(R.id.bottom_nav);
        nav.setOnItemSelectedListener(item -> {
            if (item.getItemId() == R.id.nav_home) {
                switchTo(new HomeFragment());
                return true;
            } else if (item.getItemId() == R.id.nav_lobby) {
                switchTo(new LobbyFragment());
                return true;
            }
            return false;
        });

        if (savedInstanceState == null) {
            nav.setSelectedItemId(R.id.nav_home);
        }

        var handler = new Handler(getMainLooper());
        handler.postDelayed(()->{
            if (!hasExternalStorageManagerAccess()) {
                requestExternalStorageManagerAccess();
            } else {
                CrashDetector.init(this);
            }
        }, 100);
    }

    private void switchTo(Fragment fragment) {
        getSupportFragmentManager().beginTransaction()
                .replace(R.id.selector_container, fragment)
                .commit();
    }

    public void onLaunchClicked() {
        if (isAmongUsInstalled()) {
            maybeLaunchBootstrap(AMONG_US_PACKAGE);
        } else {
            Toast.makeText(this, R.string.selector_amongus_missing, Toast.LENGTH_LONG).show();
        }
    }

    private boolean isAmongUsInstalled() {
        try {
            getPackageManager().getApplicationInfo(AMONG_US_PACKAGE, 0);
            return true;
        } catch (PackageManager.NameNotFoundException e) {
            return false;
        }
    }

    @Override
    protected void onResume() {
        super.onResume();
        if (pendingLaunchPackage != null && hasExternalStorageManagerAccess()) {
            String packageName = pendingLaunchPackage;
            pendingLaunchPackage = null;
            launchBootstrap(packageName);
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);

        if (requestCode != REQUEST_MANAGE_EXTERNAL_STORAGE || pendingLaunchPackage == null) {
            return;
        }

        if (hasExternalStorageManagerAccess()) {
            CrashDetector.init(this);
            if (pendingLaunchPackage != null) {
                String packageName = pendingLaunchPackage;
                pendingLaunchPackage = null;
                launchBootstrap(packageName);
            }
            return;
        }

        Toast.makeText(this, getString(R.string.selector_storage_permission_required), Toast.LENGTH_LONG).show();
    }

    private static boolean hasIl2Cpp(ApplicationInfo info) {
        List<String> apkPaths = new ArrayList<>();
        if (info.sourceDir != null) {
            apkPaths.add(info.sourceDir);
        }
        if (info.splitSourceDirs != null) {
            Collections.addAll(apkPaths, info.splitSourceDirs);
        }
        for (String apk : apkPaths) {
            if (apkContainsIl2Cpp(apk)) {
                return true;
            }
        }

        String nativeDir = info.nativeLibraryDir;
        if (nativeDir != null && !nativeDir.isEmpty()) {
            File dir = new File(nativeDir);
            if (new File(dir, "libil2cpp.so").exists()) {
                return true;
            }
            File[] abiDirs = dir.listFiles();
            if (abiDirs != null) {
                for (File abiDir : abiDirs) {
                    if (abiDir.isDirectory() && new File(abiDir, "libil2cpp.so").exists()) {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static boolean apkContainsIl2Cpp(String apkPath) {
        try {
            try (ZipFile zip = new ZipFile(apkPath)) {
                for (String abi : UNITY_ABIS) {
                    if (zip.getEntry("lib/" + abi + "/libil2cpp.so") != null) {
                        return true;
                    }
                }
            }
        } catch (Exception e) {
            // Unreadable APK; fall through to the nativeLibraryDir check.
        }
        return false;
    }

    private void launchBootstrap(String packageName) {
        if (requestMetadataIfNeeded(packageName)) {
            return;
        }

        Intent intent = new Intent(this, BootstrapActivity.class);
        intent.putExtra(BootstrapActivity.EXTRA_TARGET_PACKAGE, packageName);
        intent.putExtra(BootstrapActivity.EXTRA_USE_ORIGINAL_LIBUNITY,
                !FusionSettings.getUseUnstrippedLibUnityForGame(this, packageName));
        intent.putExtra(BootstrapActivity.EXTRA_USE_IL2CPP2MONO,
                FusionSettings.getUseIl2Cpp2Mono(this, packageName));

        intent.addFlags(Intent.FLAG_ACTIVITY_NO_ANIMATION | Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        startActivity(intent);
        //noinspection deprecation
        overridePendingTransition(0, 0);
        finish();
        //noinspection deprecation
        overridePendingTransition(0, 0);
    }

    private final ActivityResultLauncher<String[]> requestPermissionsLauncher =
            registerForActivityResult(new ActivityResultContracts.RequestMultiplePermissions(), isGrantedMap -> {
                for (Map.Entry<String, Boolean> entry : isGrantedMap.entrySet()) {
                    String permission = entry.getKey();
                    boolean isGranted = entry.getValue();

                    if (isGranted) {
                        Log.i(TAG, "Got permission: " +permission);
                    } else {
                        Log.e(TAG, "Permission denied: " +permission);
                    }
                }

                String packageName = pendingLaunchPackage;
                pendingLaunchPackage = null;
                if (packageName != null) {
                    launchBootstrap(packageName);
                }
            });

    private void maybeLaunchBootstrap(String packageName) {
        if (!hasExternalStorageManagerAccess()) {
            pendingLaunchPackage = packageName;
            requestExternalStorageManagerAccess();
            return;
        }

        if (requestMetadataIfNeeded(packageName)) {
            return;
        }

        try {
            var packageInfo = getPackageManager().getPackageInfo(packageName, PackageManager.GET_PERMISSIONS);
            var perms = packageInfo.requestedPermissions;
            if (perms != null) {
                ArrayList<String> newPerms = new ArrayList<>();
                for (var p : perms) {
                    if (ContextCompat.checkSelfPermission(this, p) != PackageManager.PERMISSION_GRANTED) {
                        newPerms.add(p);
                    }
                }

                if (!newPerms.isEmpty()) {
                    pendingLaunchPackage = packageName;
                    requestPermissionsLauncher.launch(newPerms.toArray(new String[0]));
                    return;
                }
            }
        } catch (Exception e) {
            Log.e(TAG, "Failure getting package info for " + packageName, e);
        }

        launchBootstrap(packageName);
    }

    private final ActivityResultLauncher<String[]> pickMetadataLauncher =
            registerForActivityResult(new ActivityResultContracts.OpenDocument(), uri -> {
                String packageName = pendingMetadataPackage;
                pendingMetadataPackage = null;
                if (uri == null || packageName == null) {
                    return;
                }

                new Thread(() -> {
                    boolean installed;
                    try (InputStream in = getContentResolver().openInputStream(uri)) {
                        installed = in != null && GlobalMetadata.installOverride(in, packageName);
                    } catch (Exception e) {
                        Log.e(TAG, "Failed to install metadata override for " + packageName, e);
                        installed = false;
                    }

                    boolean success = installed;
                    runOnUiThread(() -> {
                        if (success) {
                            maybeLaunchBootstrap(packageName);
                        } else {
                            Toast.makeText(this, getString(R.string.selector_metadata_invalid), Toast.LENGTH_LONG).show();
                        }
                    });
                }).start();
            });

    private boolean requestMetadataIfNeeded(String packageName) {
        if (FusionSettings.getUseIl2Cpp2Mono(this, packageName)) {
            return false;
        }
        if (GlobalMetadata.hasValidOverride(packageName)) {
            return false;
        }
        try {
            if (!GlobalMetadata.isEncrypted(getPackageManager().getApplicationInfo(packageName, 0))) {
                return false;
            }
        } catch (PackageManager.NameNotFoundException e) {
            return false;
        }

        new AlertDialog.Builder(this)
                .setTitle(R.string.selector_metadata_title)
                .setMessage(getString(R.string.selector_metadata_message))
                .setPositiveButton(R.string.selector_metadata_select, (dialog, which) -> {
                    pendingMetadataPackage = packageName;
                    pickMetadataLauncher.launch(new String[]{"*/*"});
                })
                .setNegativeButton(android.R.string.cancel, null)
                .show();
        return true;
    }

    private boolean hasExternalStorageManagerAccess() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) {
            return true;
        }
        return Environment.isExternalStorageManager();
    }

    private void requestExternalStorageManagerAccess() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) {
            return;
        }

        Toast.makeText(this, getString(R.string.selector_storage_permission_prompt), Toast.LENGTH_LONG).show();
        Intent intent = new Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION);
        intent.setData(Uri.parse("package:" + getPackageName()));
        try {
            startActivityForResult(intent, REQUEST_MANAGE_EXTERNAL_STORAGE);
        } catch (Exception e) {
            Log.w(TAG, "Failed to open app-specific all-files access screen, opening generic page", e);
            Intent fallbackIntent = new Intent(Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION);
            try {
                startActivityForResult(fallbackIntent, REQUEST_MANAGE_EXTERNAL_STORAGE);
            } catch (Exception inner) {
                Log.e(TAG, "Failed to open all-files access settings", inner);
                Toast.makeText(this, getString(R.string.selector_storage_permission_open_failed), Toast.LENGTH_LONG).show();
            }
        }
    }

    private record AppEntry(String packageName, String label, Drawable icon, String versionName,
                            long versionCode, boolean encryptedMetadata) {

        @NonNull
        @Override
        public String toString() {
            if (label.equals(packageName)) {
                return packageName;
            }
            return label + " (" + packageName + ")";
        }
    }

    private record RowHolder(ImageView icon, TextView name, TextView packageName,
                             TextView version) {
    }
}
