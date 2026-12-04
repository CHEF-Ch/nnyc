package com.limelight.preferences;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.preference.Preference;
import android.preference.PreferenceCategory;
import android.provider.Settings;
import android.util.AtomicFile;
import android.widget.Toast;

import androidx.core.content.FileProvider;

import com.limelight.LimeLog;
import com.limelight.R;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Adds a small "EasyTier" entry to the advanced settings category.
 *
 * <p>This is only a setup shortcut. No VPN functionality is implemented here:
 * <ul>
 *     <li>If the EasyTier app (com.kkrainbow.easytier) is installed, it is opened.</li>
 *     <li>Otherwise, if a debug build bundles {@code easytier.apk} as an asset, the
 *     asset is staged in a dedicated cache directory (off the UI thread) and handed
 *     to the system package installer through a non-exported FileProvider using a
 *     temporary read grant.</li>
 *     <li>Otherwise the official EasyTier download page is opened in a browser.</li>
 * </ul>
 */
public final class EasyTierSetup {

    private static final String EASYTIER_PACKAGE = "com.kkrainbow.easytier";
    private static final String APK_ASSET_NAME = "easytier.apk";
    /** Cache subdirectory; must match {@code nnyc_easytier_file_paths.xml}. */
    private static final String CACHE_SUBDIR = "easytier";
    private static final String FILE_PROVIDER_SUFFIX = ".easytier";
    private static final String APK_MIME_TYPE = "application/vnd.android.package-archive";
    private static final String DOWNLOAD_URL = "https://easytier.cn/guide/download.html";
    private static final String PREFERENCE_KEY = "nnyc_easytier_entry";

    private static final AtomicBoolean installInProgress = new AtomicBoolean();

    private EasyTierSetup() {
    }

    /**
     * Appends the EasyTier entry to the given category. The entry is not persisted,
     * so no other settings are touched.
     */
    public static void addTo(final Activity activity, PreferenceCategory category) {
        if (activity == null || category == null || category.findPreference(PREFERENCE_KEY) != null) {
            return;
        }

        final Preference preference = new Preference(activity);
        preference.setKey(PREFERENCE_KEY);
        preference.setPersistent(false);
        preference.setTitle(R.string.nnyc_easytier_title);
        preference.setSummary(R.string.nnyc_easytier_summary);
        preference.setOnPreferenceClickListener(p -> {
            onEntryClicked(activity);
            return true;
        });

        category.addPreference(preference);
    }

    private static void onEntryClicked(Activity activity) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.N) {
            toast(activity, R.string.nnyc_easytier_android_version);
            return;
        }
        if (isEasyTierInstalled(activity.getPackageManager())) {
            openEasyTier(activity);
        }
        else if (hasBundledApk(activity)) {
            installBundledApk(activity);
        }
        else {
            openDownloadPage(activity);
        }
    }

    private static boolean isEasyTierInstalled(PackageManager pm) {
        try {
            pm.getPackageInfo(EASYTIER_PACKAGE, 0);
            return true;
        }
        catch (Exception e) {
            return false;
        }
    }

    private static void openEasyTier(Activity activity) {
        Intent intent = activity.getPackageManager().getLaunchIntentForPackage(EASYTIER_PACKAGE);
        if (intent == null) {
            LimeLog.warning("EasyTier is installed but has no launch activity");
            toast(activity, R.string.nnyc_easytier_open_failed);
            return;
        }

        try {
            activity.startActivity(intent);
        }
        catch (ActivityNotFoundException | SecurityException e) {
            LimeLog.warning("Unable to open EasyTier: " + e);
            toast(activity, R.string.nnyc_easytier_open_failed);
        }
    }

    private static boolean hasBundledApk(Activity activity) {
        try (InputStream in = activity.getAssets().open(APK_ASSET_NAME)) {
            return in != null;
        }
        catch (IOException e) {
            return false;
        }
    }

    private static void installBundledApk(Activity activity) {
        // The FileProvider used to hand the APK to the installer only exists in
        // builds that declare it (debug builds). Fall back to the download page
        // when the installer plumbing is not part of this APK.
        if (!hasInstallerProvider(activity)) {
            LimeLog.warning("EasyTier installer FileProvider is not available in this build");
            toast(activity, R.string.nnyc_easytier_install_failed);
            openDownloadPage(activity);
            return;
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O &&
                !activity.getPackageManager().canRequestPackageInstalls()) {
            // Android 8.0+ requires the user to grant "install unknown apps" for
            // this specific source before an installer intent is honored. Ask for
            // that opt-in explicitly instead of jumping straight into Settings.
            showInstallPermissionDialog(activity);
            return;
        }

        if (!installInProgress.compareAndSet(false, true)) {
            // A staging copy is already running; ignore repeated taps.
            return;
        }

        toast(activity, R.string.nnyc_easytier_preparing);

        // Copying the APK out of the asset stream is disk work, so keep it off
        // the UI thread and only hand off to the installer afterwards.
        new Thread(() -> {
            File apk = null;
            boolean failed = false;
            try {
                apk = copyAssetToCache(activity);
            }
            catch (Exception e) {
                failed = true;
                LimeLog.warning("Failed to copy bundled EasyTier APK: " + e);
            }
            finally {
                installInProgress.set(false);
            }

            final File stagedApk = apk;
            final boolean copyFailed = failed;
            activity.runOnUiThread(() -> {
                if (isGone(activity)) {
                    return;
                }
                if (copyFailed || stagedApk == null) {
                    toast(activity, R.string.nnyc_easytier_copy_failed);
                    return;
                }
                launchInstaller(activity, stagedApk);
            });
        }, "nnyc-easytier-install").start();
    }

    private static void showInstallPermissionDialog(Activity activity) {
        if (isGone(activity)) {
            return;
        }

        new AlertDialog.Builder(activity)
                .setTitle(R.string.nnyc_easytier_permission_title)
                .setMessage(R.string.nnyc_easytier_permission_message)
                .setPositiveButton(android.R.string.ok, (dialog, which) -> {
                    if (isGone(activity)) {
                        return;
                    }
                    if (!openUnknownSourcesSettings(activity)) {
                        LimeLog.warning("No settings activity for REQUEST_INSTALL_PACKAGES");
                        toast(activity, R.string.nnyc_easytier_install_failed);
                        openDownloadPage(activity);
                    }
                })
                .setNegativeButton(android.R.string.cancel, null)
                .show();
    }

    private static File copyAssetToCache(Activity activity) throws IOException {
        File cacheDir = new File(activity.getCacheDir(), CACHE_SUBDIR);
        if (!cacheDir.isDirectory() && !cacheDir.mkdirs()) {
            throw new IOException("Unable to create the EasyTier installer cache");
        }

        AtomicFile apk = new AtomicFile(new File(cacheDir, APK_ASSET_NAME));
        FileOutputStream output = apk.startWrite();
        try (InputStream input = activity.getAssets().open(APK_ASSET_NAME)) {
            byte[] buffer = new byte[64 * 1024];
            int count;
            while ((count = input.read(buffer)) != -1) {
                output.write(buffer, 0, count);
            }
            apk.finishWrite(output);
        } catch (IOException | RuntimeException e) {
            apk.failWrite(output);
            throw e;
        }
        return apk.getBaseFile();
    }

    private static void launchInstaller(Activity activity, File apk) {
        if (isGone(activity)) {
            return;
        }

        Uri uri;
        try {
            uri = FileProvider.getUriForFile(activity,
                    activity.getPackageName() + FILE_PROVIDER_SUFFIX, apk);
        }
        catch (IllegalArgumentException e) {
            LimeLog.severe("Unable to expose staged EasyTier APK: " + e);
            toast(activity, R.string.nnyc_easytier_install_failed);
            openDownloadPage(activity);
            return;
        }

        Intent intent = new Intent(Intent.ACTION_VIEW);
        intent.setDataAndType(uri, APK_MIME_TYPE);
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        // Some installers only pick up the grant from the clip data.
        intent.setClipData(ClipData.newRawUri(APK_ASSET_NAME, uri));

        try {
            activity.startActivity(intent);
        }
        catch (ActivityNotFoundException | SecurityException e) {
            LimeLog.warning("No package installer available for the EasyTier APK: " + e);
            toast(activity, R.string.nnyc_easytier_install_failed);
            openDownloadPage(activity);
        }
    }

    private static boolean hasInstallerProvider(Activity activity) {
        try {
            return activity.getPackageManager().resolveContentProvider(
                    activity.getPackageName() + FILE_PROVIDER_SUFFIX, 0) != null;
        }
        catch (Exception e) {
            return false;
        }
    }

    private static boolean openUnknownSourcesSettings(Activity activity) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) {
            return false;
        }

        Intent intent = new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                Uri.parse("package:" + activity.getPackageName()));
        try {
            activity.startActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException | SecurityException e) {
            LimeLog.warning("Unable to open unknown app sources settings: " + e);
            return false;
        }
    }

    private static void openDownloadPage(Activity activity) {
        Intent intent = new Intent(Intent.ACTION_VIEW, Uri.parse(DOWNLOAD_URL));
        try {
            activity.startActivity(intent);
        }
        catch (ActivityNotFoundException | SecurityException e) {
            LimeLog.warning("No browser available for the EasyTier download page: " + e);
            toast(activity, R.string.nnyc_easytier_open_failed);
        }
    }

    private static boolean isGone(Activity activity) {
        return activity == null || activity.isFinishing() ||
                (Build.VERSION.SDK_INT >= Build.VERSION_CODES.JELLY_BEAN_MR1 && activity.isDestroyed());
    }

    private static void toast(Activity activity, int stringRes) {
        if (isGone(activity)) {
            return;
        }
        Toast.makeText(activity, stringRes, Toast.LENGTH_LONG).show();
    }
}
