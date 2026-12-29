namespace RetroArchSync;

// Links a platform folder on SMB with the names RetroArch uses for the same console.
sealed record RetroSystem(string Name, string[] Extensions, string? CoreFile = null, string? CoreName = null)
{
    static readonly Dictionary<string, RetroSystem> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NES"] = new("Nintendo - Nintendo Entertainment System", ["nes", "fds", "unf", "unif", "zip", "7z"],
            "fceumm_libretro_android.so", "Nintendo - NES / Famicom (FCEUmm)"),
        ["SNES"] = new("Nintendo - Super Nintendo Entertainment System", ["sfc", "smc", "zip", "7z"]),
        ["MegaDrive"] = new("Sega - Mega Drive - Genesis", ["gen", "md", "smd", "bin", "zip", "7z"]),
        ["PS1"] = new("Sony - PlayStation", ["chd", "cue", "pbp", "m3u"])
    };

    // Only these files may be removed from the TV. Saves and unknown files are never touched.
    static readonly HashSet<string> GameFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "nes", "fds", "unf", "unif", "sfc", "smc", "gen", "md", "smd", "bin",
        "chd", "cue", "pbp", "m3u", "iso", "img", "zip", "7z"
    };

    public static RetroSystem? Find(string platform) => Known.GetValueOrDefault(platform);

    public static bool IsGameFile(string path) => GameFiles.Contains(Extension(path));

    public bool Plays(string path) => Extensions.Contains(Extension(path), StringComparer.OrdinalIgnoreCase);

    static string Extension(string path) => Path.GetExtension(path).TrimStart('.');
}
