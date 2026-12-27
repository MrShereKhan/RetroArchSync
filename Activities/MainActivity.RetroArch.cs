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
            var expectedHash = SHA256.HashData(bytes);
            var launchPath = destination.FullPath;
            bool updated;
            if (HasDirectConfigAccess())
            {
                Directory.CreateDirectory(destination.NormalizedDirectory);
                updated = !File.Exists(launchPath);
                if (!updated)
                {
                    using var current = File.OpenRead(launchPath);
                    updated = !SHA256.HashData(current).SequenceEqual(expectedHash);
                }
                if (updated)
                {
                    var temporary = launchPath + "." + Guid.NewGuid().ToString("N") + ".partial";
                    try
                    {
                        File.WriteAllBytes(temporary, bytes);
                        using (var check = File.OpenRead(temporary))
                            if (!SHA256.HashData(check).SequenceEqual(expectedHash))
                                throw new IOException("Хеш записаного конфіга не збігається.");
                        File.Move(temporary, launchPath, true);
                    }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
            }
            else
            {
                var folderUri = Android.Net.Uri.Parse(configFolder!) ?? throw new Exception("Некоректна адреса папки.");
                updated = WriteConfigToSelectedFolder(folderUri, bytes, destination.FileName, expectedHash);
            }
            Toast.MakeText(this, updated ? "Конфіг оновлено." : "Хеш збігається. Конфіг без змін.", ToastLength.Short)?.Show();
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
