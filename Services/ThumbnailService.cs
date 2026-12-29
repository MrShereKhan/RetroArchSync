using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RetroArchSync;

sealed record ThumbnailProgress(string Game, int Done, int Total);
sealed record ThumbnailResult(int Downloaded, int Skipped, int Missing);

// Downloads box art for the games in RetroArch playlists from the libretro-thumbnails repositories on GitHub.
static class ThumbnailService
{
    const string Source = "https://raw.githubusercontent.com/libretro-thumbnails/";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    static readonly string[] Regions = { "(USA)", "(Japan)", "(World)", "(Europe)", "(USA, Europe)", "(Japan, USA)", "(Japan) (En)" };

    public static string[] ReadPlaylists(string root)
    {
        var folder = Path.Combine(root, "playlists");
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.lpl") : [];
    }

    public static async Task<ThumbnailResult> Download(string root, Action<ThumbnailProgress> progress, CancellationToken cancellation)
    {
        var games = new HashSet<(string System, string Label)>();
        foreach (var playlist in ReadPlaylists(root))
        {
            using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(playlist, cancellation));
            if (!json.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in items.EnumerateArray())
            {
                var label = Text(item, "label");
                var database = Text(item, "db_name");
                var system = Path.GetFileNameWithoutExtension(database.EndsWith(".lpl", StringComparison.OrdinalIgnoreCase) ? database : playlist);
                if (label.Trim().Length > 0 && system is not ("" or "." or "..") && !system.Contains('/') && !system.Contains('\\')) games.Add((system, label));
            }
        }

        int done = 0, downloaded = 0, skipped = 0, missing = 0;
        foreach (var (system, label) in games)
        {
            cancellation.ThrowIfCancellationRequested();
            progress(new(label, ++done, games.Count));
            var folder = Path.Combine(root, "thumbnails", system, "Named_Boxarts");
            var target = Path.Combine(folder, FileName(label));
            if (File.Exists(target)) { skipped++; continue; }
            var image = await Find(system, label, cancellation);
            if (image == null) { missing++; continue; }
            Directory.CreateDirectory(folder);
            var temporary = target + ".partial";
            try
            {
                await File.WriteAllBytesAsync(temporary, image, cancellation);
                File.Move(temporary, target, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            downloaded++;
        }
        return new(downloaded, skipped, missing);
    }

    static string Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";

    // RetroArch looks for thumbnails with these characters replaced.
    public static string FileName(string label) => Regex.Replace(label, "[&*/:`<>?\\\\|\"]", "_") + ".png";

    // Tries the exact label first, then the same title from the common regions.
    static async Task<byte[]?> Find(string system, string label, CancellationToken cancellation)
    {
        var title = Regex.Replace(label, @"\s*[\(\[].*$", "").Trim();
        var spaced = Regex.Replace(title, "(?<=[a-z])(?=[A-Z])", " ");
        var names = new[] { label }.Concat(new[] { title, spaced }.Distinct().SelectMany(t => Regions.Select(r => t + " " + r))).Distinct();
        foreach (var name in names)
            if (await Fetch(system, FileName(name), true, cancellation) is { } image) return image;
        return null;
    }

    static async Task<byte[]?> Fetch(string system, string file, bool followLink, CancellationToken cancellation)
    {
        var url = Source + Uri.EscapeDataString(system.Replace(' ', '_')) + "/master/Named_Boxarts/" + Uri.EscapeDataString(file);
        using var response = await Http.GetAsync(url, cancellation);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellation);
        if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return bytes;
        // Some covers are links: the file holds the name of another cover.
        if (!followLink || bytes.Length > 512) return null;
        var link = Encoding.UTF8.GetString(bytes).Trim();
        return link.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !link.Contains('/')
            ? await Fetch(system, link, false, cancellation) : null;
    }
}
