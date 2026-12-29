using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Widget;
using System.Net;
using System.Security.Cryptography;

namespace RetroArchSync;

public partial class MainActivity
{
    static readonly string[] RetroArchPackages = { "com.retroarch", "com.retroarch.aarch64", "com.retroarch.ra32" };
    const string RetroArchActivity = "com.retroarch.browser.retroactivity.RetroActivityFuture";
    const string RetroArchStartActivity = "com.retroarch.browser.mainmenu.MainMenuActivity";
    const string LegacyStoragePermission = "android.permission.WRITE_EXTERNAL_STORAGE";
    const int BackupsToKeep = 5;
    const int RestartWindowMs = 10_000;

    bool configUpdateRunning;
    long restartRequestedAt;
    byte[]? restartConfig;
    string? restartPath;

    ComponentName? FindRetroArch()
    {
        var manager = PackageManager;
        if (manager == null) return null;
        foreach (var package in RetroArchPackages)
        {
            var component = new ComponentName(package, RetroArchActivity);
            try
            {
                if (manager.GetActivityInfo(component, (PackageInfoFlags)0)?.Enabled == true)
                    return component;
            }
            catch (PackageManager.NameNotFoundException) { }
        }
        return null;
    }

    // Opens RetroArch with the config stored on the TV. Never replaces that config.
    void LaunchWithLocalConfig()
    {
        var destination = preferences.LoadDestination();
        if (!destination.Valid || !File.Exists(destination.FullPath))
        {
            Toast.MakeText(this, "На ТВ ще немає конфіга. Натисни «Оновити конфіг».", ToastLength.Long)?.Show();
            return;
        }
        if (OpenRetroArchSetupIfNeeded()) return;
        if (LaunchRetroArch(destination.FullPath)) openedInRetroArch ??= "";
    }

    // RetroArch requests storage access and unpacks its assets only from its own start screen.
    bool OpenRetroArchSetupIfNeeded()
    {
        var package = FindRetroArch()?.PackageName;
        if (package == null) return false;
        try
        {
            var info = PackageManager!.GetPackageInfo(package, (PackageInfoFlags)0)!;
            var known = preferences.RetroArchUpdateTime;
            var needsPermission = UsesLegacyStorage(info.ApplicationInfo)
                && PackageManager.CheckPermission(LegacyStoragePermission, package) != Permission.Granted;
            var updated = known != 0 && known != info.LastUpdateTime;
            if (!needsPermission && !updated)
            {
                if (known == 0) preferences.RetroArchUpdateTime = info.LastUpdateTime;
                return false;
            }
            var intent = new Intent();
            intent.SetComponent(new ComponentName(package, RetroArchStartActivity));
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
            preferences.RetroArchUpdateTime = info.LastUpdateTime;
            Toast.MakeText(this, "Перший запуск RetroArch. Дозволь доступ до файлів, дочекайся іконок, вийди через Quit і повтори запуск.", ToastLength.Long)?.Show();
            return true;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Setup: " + ex.GetType().Name);
            return false;
        }
    }

    static bool UsesLegacyStorage(ApplicationInfo? info) => info != null && (int)info.TargetSdkVersion < 30;

    // Passes the same parameters as RetroArch's own start screen, but with our config.
    // A LIBRETRO value that differs from the running session makes RetroArch exit,
    // so it is added only when a restart is wanted.
    bool LaunchRetroArch(string configPath, bool restart = false, Game? game = null)
    {
        try
        {
            var component = FindRetroArch();
            if (component == null)
            {
                Toast.MakeText(this, "RetroArch не знайдено або його екран запуску недоступний.", ToastLength.Long)?.Show();
                return false;
            }
            var package = component.PackageName;
            var info = PackageManager!.GetApplicationInfo(package, (PackageInfoFlags)0)!;
            const string shared = "/storage/emulated/0";
            var external = shared + "/Android/data/" + package + "/files";
            var intent = new Intent();
            intent.SetComponent(component);
            intent.PutExtra("CONFIGFILE", configPath);
            intent.PutExtra("IME", Android.Provider.Settings.Secure.GetString(ContentResolver, Android.Provider.Settings.Secure.DefaultInputMethod));
            intent.PutExtra("DATADIR", info.DataDir);
            intent.PutExtra("APK", info.SourceDir);
            intent.PutExtra("SDCARD", UsesLegacyStorage(info) ? shared : external);
            intent.PutExtra("EXTERNAL", external);
            if (restart) intent.PutExtra("LIBRETRO", info.DataDir + preferences.NextRestartCoreSuffix());
            if (game != null)
            {
                // The same game returns to the running session. Another one makes RetroArch exit.
                intent.PutExtra("ROM", game.Path);
                intent.PutExtra("LIBRETRO", game.CorePath);
            }
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
            return true;
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, "Не вдалося запустити RetroArch: " + ex.Message, ToastLength.Long)?.Show();
            return false;
        }
    }

    void RestartRetroArch(string configPath, byte[] config)
    {
        restartPath = configPath;
        restartConfig = config;
        restartRequestedAt = Environment.TickCount64;
        if (!LaunchRetroArch(configPath, restart: true)) restartPath = null;
    }

    // If RetroArch was running, it exits and this screen returns: open it again with the new config.
    // If it was not running, it has already started with the new config and there is nothing to do.
    void ContinueRestart()
    {
        if (restartPath is not { } path || restartConfig is not { } config) return;
        restartPath = null;
        restartConfig = null;
        if (Environment.TickCount64 - restartRequestedAt > RestartWindowMs) return;
        Window?.DecorView?.PostDelayed(() =>
        {
            try
            {
                if (HasDirectConfigAccess() && !SameConfig(path, SHA256.HashData(config))) ReplaceConfig(path, config);
                LaunchRetroArch(path);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("RetroArchSync", "Restart: " + ex.GetType().Name);
                Toast.MakeText(this, "Не вдалося перезапустити RetroArch з новим конфігом.", ToastLength.Long)?.Show();
            }
        }, 800);
    }

    async Task UpdateConfigAndLaunch()
    {
        if (configUpdateRunning) return;
        var connection = preferences.LoadSmb();
        var destination = preferences.LoadDestination();
        if (!HasConfigFolderAccess())
        {
            Toast.MakeText(this, "Надай доступ до папки в налаштуваннях SMB.", ToastLength.Long)?.Show();
            return;
        }
        configUpdateRunning = true;
        try
        {
            if (!IPAddress.TryParse(connection.Host, out _)) throw new Exception("Перевір IP у налаштуваннях SMB.");
            var bytes = await Task.Run(() => SmbClientService.DownloadSmb(connection.Host, connection.Share,
                connection.Path, connection.Username, connection.Password));
            var path = destination.FullPath;
            if (HasDirectConfigAccess())
            {
                if (homeStatus != null) homeStatus.Text = "Готую фони меню…";
                await TryPrepareMenuBackgrounds(Path.GetDirectoryName(destination.NormalizedDirectory));
                RefreshConfigAvailability();
            }
            if (File.Exists(path) && SameConfig(path, SHA256.HashData(bytes)))
            {
                Toast.MakeText(this, "На ТВ уже та сама версія конфіга.", ToastLength.Short)?.Show();
                LaunchWithLocalConfig();
                return;
            }
            if (!await (File.Exists(path) ? ConfirmConfigReplacement() : ConfirmNewConfig())) return;
            if (HasDirectConfigAccess())
            {
                BackupConfig(path);
                ReplaceConfig(path, bytes);
            }
            else
            {
                var folderUri = Android.Net.Uri.Parse(preferences.ConfigFolderUri!) ?? throw new Exception("Некоректна адреса папки.");
                WriteConfigToSelectedFolder(folderUri, bytes, destination.FileName, SHA256.HashData(bytes));
            }
            Toast.MakeText(this, "Конфіг оновлено.", ToastLength.Short)?.Show();
            if (!OpenRetroArchSetupIfNeeded()) RestartRetroArch(path, bytes);
        }
        catch (SmbUserException ex)
        {
            Android.Util.Log.Warn("RetroArchSync", ex.Diagnostic);
            Toast.MakeText(this, ex.Message, ToastLength.Long)?.Show();
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Sync: " + ex.GetType().Name);
            Toast.MakeText(this, "Не вдалося оновити конфіг. Перевір налаштування й доступ до папки.", ToastLength.Long)?.Show();
        }
        finally { configUpdateRunning = false; }
    }

    Task<bool> ConfirmConfigReplacement() => PixelDialog.Confirm(this, menuBlurBitmap,
        "Замінити конфіг на ТВ?",
        "Конфіг на ТВ відрізняється від версії на SMB. Стару версію буде збережено в папці backups.\n\nЯкщо RetroArch відкритий, він перезапуститься. Незбережений прогрес гри зникне.",
        "Замінити", "Скасувати");

    // The app cannot see whether RetroArch is running, so it always warns about the restart.
    Task<bool> ConfirmNewConfig() => PixelDialog.Confirm(this, menuBlurBitmap,
        "Записати конфіг на ТВ?",
        "Такого файлу на ТВ ще немає, його буде додано з SMB.\n\nЯкщо RetroArch відкритий, він перезапуститься. Незбережений прогрес гри зникне.",
        "Записати", "Скасувати");

    static bool SameConfig(string path, byte[] expectedHash)
    {
        using var current = File.OpenRead(path);
        return SHA256.HashData(current).SequenceEqual(expectedHash);
    }

    static void ReplaceConfig(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            if (!SameConfig(temporary, SHA256.HashData(bytes)))
                throw new IOException("Хеш записаного конфіга не збігається.");
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    static void BackupConfig(string path)
    {
        if (!File.Exists(path)) return;
        var folder = Path.Combine(Path.GetDirectoryName(path)!, "backups");
        Directory.CreateDirectory(folder);
        var stem = Path.GetFileNameWithoutExtension(path);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        File.Copy(path, Path.Combine(folder, $"{stem}-{stamp}.cfg"), true);
        // The fixed-width timestamp makes name order match age. Other files are left alone.
        var pattern = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(stem) + @"-\d{8}-\d{6}\.cfg$");
        foreach (var old in Directory.GetFiles(folder).Where(f => pattern.IsMatch(Path.GetFileName(f)))
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(BackupsToKeep))
            File.Delete(old);
    }

    bool WriteConfigToSelectedFolder(Android.Net.Uri treeUri, byte[] bytes, string fileName, byte[] expectedHash)
    {
        var treeId = Android.Provider.DocumentsContract.GetTreeDocumentId(treeUri);
        var childrenUri = Android.Provider.DocumentsContract.BuildChildDocumentsUriUsingTree(treeUri, treeId)
            ?? throw new Exception("Не вдалося відкрити папку.");
        Android.Net.Uri? fileUri = null;
        using (var cursor = ContentResolver!.Query(childrenUri,
            new[] { Android.Provider.DocumentsContract.Document.ColumnDocumentId, Android.Provider.DocumentsContract.Document.ColumnDisplayName },
            null, null, null))
        {
            if (cursor != null)
            {
                var idColumn = cursor.GetColumnIndex(Android.Provider.DocumentsContract.Document.ColumnDocumentId);
                var nameColumn = cursor.GetColumnIndex(Android.Provider.DocumentsContract.Document.ColumnDisplayName);
                while (cursor.MoveToNext())
                {
                    if (nameColumn >= 0 && string.Equals(cursor.GetString(nameColumn), fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        fileUri = Android.Provider.DocumentsContract.BuildDocumentUriUsingTree(treeUri, cursor.GetString(idColumn)!);
                        break;
                    }
                }
            }
        }
        if (fileUri != null)
        {
            using var current = ContentResolver!.OpenInputStream(fileUri) ?? throw new IOException("Не вдалося прочитати конфіг.");
            if (SHA256.HashData(current).SequenceEqual(expectedHash)) return false;
        }
        if (fileUri == null)
        {
            var parent = Android.Provider.DocumentsContract.BuildDocumentUriUsingTree(treeUri, treeId);
            if (parent == null) throw new Exception("Не вдалося відкрити папку.");
            fileUri = Android.Provider.DocumentsContract.CreateDocument(ContentResolver, parent, "application/octet-stream", fileName);
        }
        if (fileUri == null) throw new Exception("Не вдалося створити конфіг у вибраній папці.");
        using (var stream = ContentResolver!.OpenOutputStream(fileUri, "wt") ?? throw new Exception("Android не відкрив файл конфіга для запису."))
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }
        using var verify = ContentResolver!.OpenInputStream(fileUri) ?? throw new IOException("Не вдалося перевірити конфіг.");
        if (!SHA256.HashData(verify).SequenceEqual(expectedHash))
            throw new IOException("Хеш записаного конфіга не збігається.");
        return true;
    }

}
