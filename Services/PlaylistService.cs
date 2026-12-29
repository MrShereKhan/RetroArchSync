using System.Text.Encodings.Web;
using System.Text.Json;

namespace RetroArchSync;

// Writes a RetroArch 1.22 playlist, so the games do not have to be scanned on the TV.
static class PlaylistService
{
    const string Detect = "DETECT";

    sealed record Current(List<string> Paths, string CorePath, string CoreName);

    public static string FilePath(string root, RetroSystem system) => Path.Combine(root, "playlists", system.Name + ".lpl");

    // One row per game: false also when the current playlist holds duplicates or games from other folders.
    public static bool UpToDate(string root, RetroSystem system, IEnumerable<string> games)
    {
        var current = Read(FilePath(root, system));
        return current != null && current.Paths.Order(StringComparer.Ordinal).SequenceEqual(games.Order(StringComparer.Ordinal))
            && (system.CoreFile == null || current.CorePath.EndsWith("/" + system.CoreFile, StringComparison.Ordinal));
    }

    public static void Write(string root, RetroSystem system, string folder, IEnumerable<string> games, string? package)
    {
        var target = FilePath(root, system);
        var current = Read(target);
        string corePath = current?.CorePath ?? Detect, coreName = current?.CoreName ?? Detect;
        if (system.CoreFile != null && package != null)
        {
            corePath = $"/data/user/0/{package}/cores/{system.CoreFile}";
            coreName = system.CoreName!;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + ".partial";
        try
        {
            using (var output = File.Create(temporary))
            using (var json = new Utf8JsonWriter(output, new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                json.WriteStartObject();
                json.WriteString("version", "1.5");
                json.WriteString("default_core_path", corePath == Detect ? "" : corePath);
                json.WriteString("default_core_name", corePath == Detect ? "" : coreName);
                foreach (var name in new[] { "label_display_mode", "right_thumbnail_mode", "left_thumbnail_mode", "thumbnail_match_mode", "sort_mode" })
                    json.WriteNumber(name, 0);
                // Lets "Refresh Playlist" in RetroArch repeat the same result.
                json.WriteString("scan_content_dir", folder);
                json.WriteString("scan_file_exts", string.Join('|', system.Extensions));
                json.WriteString("scan_dat_file_path", "");
                json.WriteBoolean("scan_search_recursively", true);
                json.WriteBoolean("scan_search_archives", false);
                json.WriteBoolean("scan_filter_dat_content", false);
                json.WriteBoolean("scan_overwrite_playlist", true);
                json.WriteStartArray("items");
                foreach (var game in games.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    json.WriteStartObject();
                    json.WriteString("path", game);
                    json.WriteString("label", Path.GetFileNameWithoutExtension(game));
                    // DETECT makes RetroArch use the default core above, or ask when there is none.
                    json.WriteString("core_path", Detect);
                    json.WriteString("core_name", Detect);
                    json.WriteString("crc32", "00000000|crc");
                    json.WriteString("db_name", system.Name + ".lpl");
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            if (File.Exists(target)) File.Copy(target, target + ".bak", true);
            File.Move(temporary, target, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    // Games with a known core. A game without its own core uses the one from the playlist.
    public static List<(string Path, string Label, string CorePath)> ReadGames(string playlist)
    {
        var games = new List<(string, string, string)>();
        if (Read(playlist) is not { } current) return games;
        using var json = JsonDocument.Parse(File.ReadAllBytes(playlist));
        foreach (var item in json.RootElement.GetProperty("items").EnumerateArray())
        {
            string path = Text(item, "path"), label = Text(item, "label"), core = Text(item, "core_path");
            if (core is "" or Detect) core = current.CorePath;
            if (path.Length == 0 || core == Detect) continue;
            games.Add((path, label.Length > 0 ? label : Path.GetFileNameWithoutExtension(path), core));
        }
        return games;
    }

    static Current? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            var paths = new List<string>();
            var cores = new List<(string Path, string Name)> { (Text(json.RootElement, "default_core_path"), Text(json.RootElement, "default_core_name")) };
            foreach (var item in json.RootElement.GetProperty("items").EnumerateArray())
            {
                paths.Add(Text(item, "path"));
                cores.Add((Text(item, "core_path"), Text(item, "core_name")));
            }
            // The default core wins, then the core chosen for a game.
            var core = cores.FirstOrDefault(c => c.Path is not ("" or Detect) && c.Name is not ("" or Detect), (Path: Detect, Name: Detect));
            return new(paths, core.Path, core.Name);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
