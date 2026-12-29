using System.Text.RegularExpressions;

namespace RetroArchSync;

sealed record Game(string Path, string Title, string Subtitle, string CorePath, string CoverPath);
sealed record GameShelf(string System, string Name, List<Game> Games);

// Reads the games for the shelf screen from the RetroArch playlists.
static class GameLibrary
{
    // Returns only consoles with a known core and games that are still on the TV.
    public static List<GameShelf> Load(string root)
    {
        var shelves = new List<GameShelf>();
        foreach (var playlist in ThumbnailService.ReadPlaylists(root))
        {
            var system = Path.GetFileNameWithoutExtension(playlist);
            var covers = Path.Combine(root, "thumbnails", system, "Named_Boxarts");
            var games = PlaylistService.ReadGames(playlist)
                .Where(g => File.Exists(g.Path))
                .DistinctBy(g => g.Path, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var (title, subtitle) = SplitTitle(g.Label);
                    return new Game(g.Path, title, subtitle, g.CorePath, Path.Combine(covers, ThumbnailService.FileName(g.Label)));
                })
                .OrderBy(g => Path.GetFileName(g.Path), StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (games.Count > 0) shelves.Add(new(system, RetroSystem.ShortName(system), games));
        }
        return shelves.OrderBy(s => RetroSystem.Order(s.System)).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // "Legend of Zelda, The (U) (PRG1) [!]" becomes "The Legend of Zelda". Text after " - " goes to the second line.
    static (string Title, string Subtitle) SplitTitle(string label)
    {
        var name = Regex.Replace(label, @"\s*[\(\[].*$", "").Trim();
        if (name.Length == 0) name = label.Trim();
        var parts = name.Split(" - ", 2);
        var title = Regex.Replace(parts[0], "^(.+), (The|A|An)$", "$2 $1");
        return (title, parts.Length > 1 ? parts[1] : "");
    }
}
