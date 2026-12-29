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

    public string[] LoadRomPlatforms()
    {
        try { return System.Text.Json.JsonSerializer.Deserialize(preferences.GetString("romPlatforms", "[]") ?? "[]", RomJsonContext.Default.StringArray) ?? []; }
        catch (System.Text.Json.JsonException) { return []; }
    }

    public string RomDirectory
    {
        get => preferences.GetString("romDirectory", "/storage/emulated/0/RetroArch/Downloads") ?? "/storage/emulated/0/RetroArch/Downloads";
        set => preferences.Edit()!.PutString("romDirectory", value)!.Apply();
    }

    public void SaveRomPlatforms(IEnumerable<string> names) => preferences.Edit()!
        .PutString("romPlatforms", System.Text.Json.JsonSerializer.Serialize(names.ToArray(), RomJsonContext.Default.StringArray))!.Apply();

    public void SaveFocus(string screen, string element) =>
        preferences.Edit()!.PutString("focus." + screen, element)!.Apply();

    public string? ConfigFolderUri
    {
        get => preferences.GetString("configFolderUri", null);
        set => preferences.Edit()!.PutString("configFolderUri", value)!.Apply();
    }

    // Install or update time of the RetroArch build whose start screen was already opened.
    public long RetroArchUpdateTime
    {
        get => preferences.GetLong("retroArchUpdateTime", 0);
        set => preferences.Edit()!.PutLong("retroArchUpdateTime", value)!.Apply();
    }

    // Both values name the same cores folder, but RetroArch compares them as text.
    public string NextRestartCoreSuffix()
    {
        var alternate = !preferences.GetBoolean("restartCoreAlternate", false);
        preferences.Edit()!.PutBoolean("restartCoreAlternate", alternate)!.Apply();
        return alternate ? "/cores/./" : "/cores";
    }

    public ConfigDestination LoadDestination()
    {
        var directory = preferences.GetString("configDirectory", ConfigDestination.Default.DirectoryPath) ?? "";
        return new ConfigDestination(directory, CurrentConfig);
    }

    // Name of the config that was installed last. "Запустити" opens it.
    public string CurrentConfig
    {
        get => preferences.GetString("currentConfig", null) ?? LegacyConfigPath.Split('/')[^1];
        set => preferences.Edit()!.PutString("currentConfig", value)!.Apply();
    }

    // Versions before 1.4 kept the folder and the file in one value.
    string LegacyConfigPath => (preferences.GetString("path", null) ?? "Configs/RetroArch-master.cfg").Trim().Replace('\\', '/');

    string LegacyConfigFolder => LegacyConfigPath.LastIndexOf('/') is > 0 and var slash ? LegacyConfigPath[..slash] : "";

    public void SaveDestinationDirectory(string directory) =>
        preferences.Edit()!.PutString("configDirectory", directory)!.Apply();

    public SmbConnection LoadSmb() => new(
        preferences.GetString("host", "")?.Trim() ?? "",
        preferences.GetString("share", "")?.Trim() ?? "",
        preferences.GetString("username", "")?.Trim() ?? "",
        preferences.GetString("password", "") ?? "",
        preferences.GetString("configFolder", null) ?? LegacyConfigFolder);

    public void SaveSmb(SmbConnection connection) => preferences.Edit()!
        .PutString("host", connection.Host)!
        .PutString("share", connection.Share)!
        .PutString("username", connection.Username)!
        .PutString("password", connection.Password)!
        .PutString("configFolder", connection.ConfigFolder)!
        .Apply();
}
