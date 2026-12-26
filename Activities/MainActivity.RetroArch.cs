using Android.App;
using Android.Content;
using Android.Widget;
using System.Net;

namespace RetroArchSync;

public partial class MainActivity
{
    void LaunchRetroArch(bool useConfig)
    {
        try
        {
            var intent = new Intent();
            intent.SetClassName("com.retroarch", "com.retroarch.browser.retroactivity.RetroActivityFuture");
            if (useConfig) intent.PutExtra("CONFIGFILE", preferences.LoadDestination().FullPath);
            intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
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
            if (HasDirectConfigAccess())
            {
                Directory.CreateDirectory(destination.NormalizedDirectory);
                File.WriteAllBytes(destination.FullPath, bytes);
            }
            else
            {
                var folderUri = Android.Net.Uri.Parse(configFolder!) ?? throw new Exception("Некоректна адреса папки.");
                WriteConfigToSelectedFolder(folderUri, bytes, destination.FileName);
            }
            Toast.MakeText(this, $"Конфіг синхронізовано ({bytes.Length:N0} байт).", ToastLength.Short)?.Show();
            LaunchRetroArch(true);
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
