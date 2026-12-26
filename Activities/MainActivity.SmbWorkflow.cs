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
            password.Text ?? "", remotePath.Text?.Trim().Replace('\\', '/').TrimStart('/') ?? ""));
        if (previous != preferences.LoadSmb())
        {
            smbCheckVersion++;
            checkingConnection = null;
            configFileReady = false;
            if (testButton != null) testButton.Enabled = true;
            SetSmbStatus("Параметри змінено. Перевір з’єднання.", null);
        }
        if (showStatus) SetSmbStatus("Параметри збережено.", null);
    }

    async Task TestConnection()
    {
        SaveSettings(false);
        await CheckSmbAccess(playSound: true);
    }

    async Task CheckSmbAccess(bool playSound = false)
    {
        var connection = preferences.LoadSmb();
        if (checkingConnection == connection) return;
        configFileReady = false;
        smbStatusAvailable = null;
        RefreshConfigAvailability();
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
        if (testButton != null) testButton.Enabled = false;
        SetSmbStatus("Перевіряю з’єднання…", null);
        try
        {
            await Task.Run(() => SmbClientService.ProbeSmb(connection.Host, connection.Share, connection.Username, connection.Password));
            if (version != smbCheckVersion) return;
            SetSmbStatus("З’єднання встановлено. Ресурс доступний.", true);
            try
            {
                await Task.Run(() => SmbClientService.DownloadSmb(connection.Host, connection.Share,
                    connection.Path, connection.Username, connection.Password));
                if (version != smbCheckVersion) return;
                configFileReady = true;
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("RetroArchSync", "Config check: " + ex.GetType().Name);
            }
            RefreshConfigAvailability();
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
                if (testButton != null) testButton.Enabled = true;
                RefreshConfigAvailability();
            }
        }
    }

}
