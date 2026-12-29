using Android.App;
using Android.Content;
using Android.Widget;
using System.Net;

namespace RetroArchSync;

public partial class MainActivity
{
    void SaveSettings(bool showStatus)
    {
        if (host == null || share == null || username == null || password == null || remotePath == null) return;
        var previous = preferences.LoadSmb();
        preferences.SaveSmb(new SmbConnection(
            host.Text?.Trim() ?? "", share.Text?.Trim() ?? "", username.Text?.Trim() ?? "",
            password.Text ?? "", remotePath.Text?.Trim().Replace('\\', '/').Trim('/') ?? ""));
        if (previous != preferences.LoadSmb())
        {
            smbCheckVersion++;
            checkingConnection = null;
            checkedConnection = null;
            configFileReady = false;
            SetSmbStatus("Параметри змінено. Перевір з’єднання.", null);
        }
        if (showStatus) SetSmbStatus("Параметри збережено.", null);
    }

    static List<string> ListConfigs(SmbConnection connection) =>
        SmbClientService.ListDirectory(connection, connection.ConfigFolder)
            .Where(e => !e.Folder && e.Name.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    async Task TestConnection()
    {
        SaveSettings(false);
        await CheckSmbAccess(playSound: true);
    }

    // The connection that the shown status belongs to.
    SmbConnection? checkedConnection;

    async Task CheckSmbAccess(bool playSound = false)
    {
        var connection = preferences.LoadSmb();
        // The check button always starts a new check and drops the result of the running one.
        if (checkingConnection == connection && !playSound) return;
        // A repeated check of the same connection keeps the known result until the new one arrives.
        var quiet = checkedConnection == connection && !playSound;
        if (!quiet)
        {
            configFileReady = false;
            smbStatusAvailable = null;
            RefreshConfigAvailability();
        }
        if (!connection.Complete)
        {
            SetSmbStatus("Заповни всі поля SMB для перевірки доступу.", null);
            return;
        }
        if (!IPAddress.TryParse(connection.Host, out _))
        {
            SetSmbStatus("Вкажи коректну IP-адресу сервера.", false);
            return;
        }
        var version = ++smbCheckVersion;
        checkingConnection = connection;
        if (!quiet) SetSmbStatus("Перевіряю з’єднання…", null);
        try
        {
            await Task.Run(() => SmbClientService.ProbeSmb(connection.Host, connection.Share, connection.Username, connection.Password));
            var ready = false;
            try { ready = (await Task.Run(() => ListConfigs(connection))).Count > 0; }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("RetroArchSync", "Config check: " + ex.GetType().Name);
            }
            if (version != smbCheckVersion) return;
            configFileReady = ready;
            if (!quiet || smbStatusAvailable != true) SetSmbStatus("З’єднання встановлено. Ресурс доступний.", true);
            if (playSound) PlayTone(Android.Media.Tone.PropAck, 100);
        }
        catch (SmbUserException ex)
        {
            Android.Util.Log.Warn("RetroArchSync", ex.Diagnostic);
            if (version != smbCheckVersion) return;
            SetSmbStatus(ex.Message, false);
            if (playSound) PlayTone(Android.Media.Tone.PropNack, 100);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "SMB check: " + ex.GetType().Name);
            if (version != smbCheckVersion) return;
            SetSmbStatus("Не вдалося перевірити з’єднання. Перевір мережу й адресу сервера.", false);
            if (playSound) PlayTone(Android.Media.Tone.PropNack, 100);
        }
        finally
        {
            if (version == smbCheckVersion)
            {
                checkingConnection = null;
                checkedConnection = connection;
                RefreshConfigAvailability();
            }
        }
    }

}
