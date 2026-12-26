using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Widget;
using System.Net;

namespace RetroArchSync;

public partial class MainActivity
{
    static readonly object LaunchStampLock = new();
    static long lastLaunchTicks;

    static string CreateLaunchFileName(string sourceFileName)
    {
        lock (LaunchStampLock)
        {
            lastLaunchTicks = Math.Max(DateTime.UtcNow.Ticks, lastLaunchTicks + 1);
            var stamp = new DateTime(lastLaunchTicks, DateTimeKind.Utc)
                .ToString("yyyyMMdd-HHmmss-fffffff", System.Globalization.CultureInfo.InvariantCulture);
            var stem = Path.GetFileNameWithoutExtension(sourceFileName);
            return $"{stem}-{stamp}.cfg";
        }
    }
    static readonly string[] RetroArchPackages = { "com.retroarch", "com.retroarch.aarch64", "com.retroarch.ra32" };
    const string RetroArchActivity = "com.retroarch.browser.retroactivity.RetroActivityFuture";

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

    void LaunchRetroArch(bool useConfig, string? configPath = null)
    {
        try
        {
            var component = FindRetroArch();
            if (component == null)
            {
                Toast.MakeText(this, "RetroArch не знайдено або його екран запуску недоступний.", ToastLength.Long)?.Show();
                return;
            }
            var intent = new Intent();
            intent.SetComponent(component);
            if (useConfig)
            {
                if (string.IsNullOrWhiteSpace(configPath))
                    throw new IOException("Не вказано шлях конфіга.");
                intent.PutExtra("CONFIGFILE", configPath);
            }
            // Preserve the running RetroArch task.
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
        }
        catch (Exception ex) { Toast.MakeText(this, "Не вдалося запустити RetroArch: " + ex.Message, ToastLength.Long)?.Show(); }
    }

    async Task SyncAndLaunch()
    {
        var connection = preferences.LoadSmb();
        var h = connection.Host;
        var s = connection.Share;
        var p = connection.Path;
        var u = connection.Username;
        var pw = connection.Password;
        var configFolder = preferences.ConfigFolderUri;
        var destination = preferences.LoadDestination();
        if (!HasConfigFolderAccess())
        {
            Toast.MakeText(this, "Надай доступ до папки в налаштуваннях SMB.", ToastLength.Long)?.Show();
            return;
        }
        try
        {
            if (!IPAddress.TryParse(h, out _)) throw new Exception("Перевір IP у налаштуваннях SMB.");
            var bytes = await Task.Run(() => SmbClientService.DownloadSmb(h, s, p, u, pw));
            // RetroArch may save its previous config while its task is being cleared.
            // A fresh path prevents that session from overwriting this launch's config.
            var launchFileName = CreateLaunchFileName(destination.FileName);
            var launchPath = Path.Combine(destination.NormalizedDirectory, launchFileName);
            if (HasDirectConfigAccess())
            {
                Directory.CreateDirectory(destination.NormalizedDirectory);
                File.WriteAllBytes(launchPath, bytes);
                if (new FileInfo(launchPath).Length != bytes.Length)
                    throw new IOException("Розмір записаного конфіга не збігається.");
            }
            else
            {
                var folderUri = Android.Net.Uri.Parse(configFolder!) ?? throw new Exception("Некоректна адреса папки.");
                WriteConfigToSelectedFolder(folderUri, bytes, launchFileName);
            }
            Toast.MakeText(this, $"Конфіг синхронізовано ({bytes.Length:N0} байт).", ToastLength.Short)?.Show();
            LaunchRetroArch(true, launchPath);
        }
        catch (SmbUserException ex)
        {
            Android.Util.Log.Warn("RetroArchSync", ex.Diagnostic);
            Toast.MakeText(this, ex.Message, ToastLength.Long)?.Show();
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Sync: " + ex.GetType().Name);
            Toast.MakeText(this, "Не вдалося синхронізувати конфіг. Перевір налаштування й доступ до папки.", ToastLength.Long)?.Show();
        }
    }

    void WriteConfigToSelectedFolder(Android.Net.Uri treeUri, byte[] bytes, string fileName)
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
        if (fileUri == null)
        {
            var parent = Android.Provider.DocumentsContract.BuildDocumentUriUsingTree(treeUri, treeId);
            if (parent == null) throw new Exception("Не вдалося відкрити папку.");
            fileUri = Android.Provider.DocumentsContract.CreateDocument(ContentResolver, parent, "application/octet-stream", fileName);
        }
        if (fileUri == null) throw new Exception("Не вдалося створити конфіг у вибраній папці.");
        using var stream = ContentResolver!.OpenOutputStream(fileUri, "wt") ?? throw new Exception("Android не відкрив файл конфіга для запису.");
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

}
