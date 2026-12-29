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
    const int SmallFile = 256 * 1024;

    bool configUpdateRunning;
    long restartRequestedAt;
    byte[]? restartConfig;
    string? restartPath;
    List<(string Path, byte[] Bytes)> restartFiles = [];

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
        LaunchRetroArch(destination.FullPath);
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
            Toast.MakeText(this, "Перший запуск RetroArch. Дозволь доступ до файлів, дочекайся іконок, вийди через Quit і натисни «Запустити» ще раз.", ToastLength.Long)?.Show();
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
    bool LaunchRetroArch(string configPath, bool restart = false)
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

    void RestartRetroArch(string configPath, byte[] config, List<(string Path, byte[] Bytes)> files)
    {
        restartFiles = files;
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
        var files = restartFiles;
        restartFiles = [];
        if (Environment.TickCount64 - restartRequestedAt > RestartWindowMs) return;
        Window?.DecorView?.PostDelayed(() =>
        {
            try
            {
                if (HasDirectConfigAccess() && !SameConfig(path, SHA256.HashData(config))) ReplaceConfig(path, config);
                // RetroArch may save its core options while it closes, so the small setup files are checked again.
                foreach (var (file, content) in files)
                    if (!File.Exists(file) || !SameConfig(file, SHA256.HashData(content))) ReplaceConfig(file, content);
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
        if (!HasConfigFolderAccess())
        {
            Toast.MakeText(this, "Надай доступ до папки в налаштуваннях SMB.", ToastLength.Long)?.Show();
            return;
        }
        configUpdateRunning = true;
        void Show(string text) { if (homeStatus != null) homeStatus.Text = text; }
        var staging = Path.Combine(CacheDir!.AbsolutePath, "setup");
        try
        {
            if (!IPAddress.TryParse(connection.Host, out _)) throw new Exception("Перевір IP у налаштуваннях SMB.");
            Show("Читаю список конфігів…");
            var fileName = await ChooseConfig(connection);
            if (fileName == null) return;
            var configPath = connection.ConfigFolder.Length == 0 ? fileName : connection.ConfigFolder + "/" + fileName;
            var destination = preferences.LoadDestination() with { FileName = fileName };
            Show("Читаю конфіг…");
            var bytes = await Task.Run(() => SmbClientService.DownloadSmb(connection.Host, connection.Share,
                configPath, connection.Username, connection.Password));
            var path = destination.FullPath;
            var installed = preferences.LoadDestination().FullPath;
            var keepsPersonal = HasDirectConfigAccess() && File.Exists(installed);
            if (keepsPersonal) bytes = PersonalSettings.Keep(bytes, File.ReadAllBytes(installed));
            // The config folder is RetroArch/config, so its parent is the RetroArch folder.
            var root = Path.GetDirectoryName(destination.NormalizedDirectory);
            Show("Перевіряю сетап…");
            var setup = await Task.Run(() =>
            {
                using var remote = new SmbFiles(connection);
                if (HasDirectConfigAccess() && !string.IsNullOrEmpty(root))
                    return SetupService.Prepare(remote, configPath, root, staging, CancellationToken.None);
                if (remote.List(SetupService.RemoteFolder(configPath)) != null)
                    throw new SetupException("Для сетапа потрібен доступ до всіх файлів. Надай його в налаштуваннях SMB.");
                return null;
            });
            var sameConfig = File.Exists(path) && SameConfig(path, SHA256.HashData(bytes));
            if (sameConfig && setup is not { Empty: false })
            {
                if (setup != null) SetupService.SaveState(setup, root!);
                preferences.CurrentConfig = fileName;
                Toast.MakeText(this, setup == null ? "На ТВ уже та сама версія конфіга." : $"На ТВ уже встановлено сетап {setup.Id}.", ToastLength.Short)?.Show();
                LaunchWithLocalConfig();
                return;
            }
            if (!await ConfirmUpdate(setup, destination.FileName, File.Exists(path), sameConfig, keepsPersonal)) return;
            var files = new List<(string Path, byte[] Bytes)>();
            if (HasDirectConfigAccess())
            {
                Show("Записую файли…");
                await Task.Run(() =>
                {
                    if (setup != null)
                    {
                        foreach (var change in setup.Changes.Where(c => new FileInfo(c.Staged).Length <= SmallFile))
                            files.Add((Path.Combine(root!, change.Target), File.ReadAllBytes(change.Staged)));
                        SetupService.Apply(setup, root!, DateTime.Now, sameConfig ? null : "конфіг: config/" + fileName);
                    }
                    if (sameConfig) return;
                    BackupConfig(path);
                    ReplaceConfig(path, bytes);
                });
            }
            else
            {
                var folderUri = Android.Net.Uri.Parse(preferences.ConfigFolderUri!) ?? throw new Exception("Некоректна адреса папки.");
                WriteConfigToSelectedFolder(folderUri, bytes, destination.FileName, SHA256.HashData(bytes));
            }
            // Only an installed config becomes the current one, so Cancel changes nothing.
            preferences.CurrentConfig = fileName;
            Toast.MakeText(this, setup == null ? "Конфіг оновлено." : $"Сетап {setup.Id} встановлено.", ToastLength.Short)?.Show();
            if (!OpenRetroArchSetupIfNeeded()) RestartRetroArch(path, bytes, files);
        }
        catch (SetupException ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Setup rejected");
            Toast.MakeText(this, ex.Message, ToastLength.Long)?.Show();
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
        finally
        {
            configUpdateRunning = false;
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            catch (IOException) { }
            if (!IsDestroyed) RefreshConfigAvailability();
        }
    }

    // Returns null when the window was closed without a choice.
    async Task<string?> ChooseConfig(SmbConnection connection)
    {
        var (configs, setups) = await Task.Run(() =>
        {
            using var remote = new SmbFiles(connection);
            var folder = SetupService.RemoteFolder(connection.ConfigFolder + "/x.cfg");
            var names = (remote.List(folder[..folder.LastIndexOf('/')]) ?? []).Where(e => e.Folder).Select(e => e.Name);
            return (ListConfigs(connection), names.ToHashSet(StringComparer.OrdinalIgnoreCase));
        });
        if (IsDestroyed) return null;
        if (configs.Count == 0) throw new SetupException("У папці конфігів на SMB немає файлів .cfg.");
        // Configs with a setup come first: they are the ones made for this window.
        configs = configs.OrderByDescending(c => setups.Contains(Path.GetFileNameWithoutExtension(c))).ToList();
        var current = File.Exists(preferences.LoadDestination().FullPath)
            ? configs.FindIndex(c => string.Equals(c, preferences.CurrentConfig, StringComparison.OrdinalIgnoreCase)) : -1;
        var labels = configs.Select((c, i) => Path.GetFileNameWithoutExtension(c)
            + (setups.Contains(Path.GetFileNameWithoutExtension(c)) ? " · сетап" : "") + (i == current ? " · зараз на ТВ" : "")).ToArray();
        var choice = await PixelDialog.Pick(this, menuBlurBitmap, "Який конфіг установити?", labels, Math.Max(0, current));
        return choice < 0 ? null : configs[choice];
    }

    // The app cannot see whether RetroArch is running, so it always warns about the restart.
    Task<bool> ConfirmUpdate(SetupPlan? setup, string fileName, bool configExists, bool sameConfig, bool keepsPersonal)
    {
        var restart = (keepsPersonal ? PersonalSettings.Description + "\n" : "")
            + "Якщо RetroArch відкритий, він перезапуститься. Незбережений прогрес гри зникне.";
        var config = sameConfig ? null : (configExists ? "змінити: " : "додати: ") + "config/" + fileName;
        if (setup == null)
            return PixelDialog.Confirm(this, menuBlurBitmap, configExists ? "Замінити конфіг на ТВ?" : "Записати конфіг на ТВ?",
                "Для цього конфіга сетапа немає, оновиться лише конфіг.\n" + config + "\n\n"
                + (configExists ? "Старий конфіг збережеться в папці backups. " : "") + restart,
                configExists ? "Замінити" : "Записати", "Скасувати");
        var lines = SetupService.Describe(setup).ToList();
        if (config != null) lines.Insert(0, config);
        return PixelDialog.Confirm(this, menuBlurBitmap, $"Встановити сетап {setup.Id}?",
            $"{setup.Title}. Файлів зміниться: {lines.Count}. Старі збережуться в папці backups.\n{restart}\n\n" + string.Join("\n", lines),
            "Встановити", "Скасувати");
    }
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
