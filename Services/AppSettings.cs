using Android.Content;
using Android.OS;

namespace RetroArchSync;

sealed class AppSettings
{
    readonly ISharedPreferences preferences;

    public AppSettings(Context context)
    {
        preferences = context.GetSharedPreferences("settings", FileCreationMode.Private)!;
    }

    public int BackgroundIndex
    {
        get => preferences.GetInt("backgroundIndex", 0);
        set => preferences.Edit()!.PutInt("backgroundIndex", value)!.Apply();
    }

    public string? GetFocus(string screen) => preferences.GetString("focus." + screen, null);

    public void SaveFocus(string screen, string element) =>
        preferences.Edit()!.PutString("focus." + screen, element)!.Apply();

    public string? ConfigFolderUri
    {
        get => preferences.GetString("configFolderUri", null);
        set => preferences.Edit()!.PutString("configFolderUri", value)!.Apply();
    }

    public ConfigDestination LoadDestination()
    {
        var directory = preferences.GetString("configDirectory", ConfigDestination.Default.DirectoryPath) ?? "";
        var remotePath = LoadSmb().Path.Replace('\\', '/');
        var fileName = remotePath.Split('/').LastOrDefault() ?? "";
        return new ConfigDestination(directory, fileName);
    }

    public void SaveDestinationDirectory(string directory) =>
        preferences.Edit()!.PutString("configDirectory", directory)!.Apply();

    public void SaveDestinationFile(string directory, string fileName) => preferences.Edit()!
        .PutString("configDirectory", directory)!
        .PutString("configFileName", fileName)!
        .Apply();

    public SmbConnection LoadSmb() => new(
        preferences.GetString("host", "")?.Trim() ?? "",
        preferences.GetString("share", "")?.Trim() ?? "",
        preferences.GetString("username", "")?.Trim() ?? "",
        preferences.GetString("password", "") ?? "",
        preferences.GetString("path", "Configs/RetroArch-master.cfg")?.Trim() ?? "");

    public void SaveSmb(SmbConnection connection) => preferences.Edit()!
        .PutString("host", connection.Host)!
        .PutString("share", connection.Share)!
        .PutString("username", connection.Username)!
        .PutString("password", connection.Password)!
        .PutString("path", connection.Path)!
        .Apply();
}
