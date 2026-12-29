using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RetroArchSync;

sealed class SetupException(string message) : Exception(message);

sealed record SetupItem(string Source, string Target, string Note);
sealed record SetupChange(string Target, string Note, string Staged, bool Exists);

// Files are staged in the app cache first, so nothing on the TV changes until the whole setup has arrived.
sealed record SetupPlan(string Id, string Title, List<SetupItem> Items, List<SetupChange> Changes, List<string> Removed)
{
    public bool Empty => Changes.Count + Removed.Count == 0;
}

// A setup is the SMB folder Setups/<config name> with setup.txt and the files that belong to that config.
static class SetupService
{
    const string Manifest = "setup.txt";
    const string StateFile = "setup-current.txt";
    const string LogFile = "setup-log.txt";
    const string BackupFolder = "config/backups";
    const int BackupsToKeep = 5;
    const long MaxFileSize = 64 * 1024 * 1024;

    // Configs/Purple.cfg uses Setups/Purple, next to the Configs folder.
    public static string RemoteFolder(string configPath)
    {
        var parts = configPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return string.Join('/', parts.SkipLast(2).Append("Setups").Append(Path.GetFileNameWithoutExtension(parts.LastOrDefault() ?? "")));
    }

    // Compares only. Returns null when the config has no setup folder.
    public static SetupPlan? Prepare(IRemoteFiles remote, string configPath, string root, string staging, CancellationToken cancellation)
    {
        var folder = RemoteFolder(configPath);
        var id = folder.Split('/')[^1];
        if (id.Length == 0 || remote.List(folder) is not { } entries) return null;

        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        var listed = new Dictionary<string, List<RemoteEntry>>(StringComparer.OrdinalIgnoreCase) { [""] = entries };
        string Fetch(string relative, string name)
        {
            var slash = relative.LastIndexOf('/');
            var parent = slash < 0 ? "" : relative[..slash];
            if (!listed.TryGetValue(parent, out var siblings))
                listed[parent] = siblings = remote.List(folder + "/" + parent) ?? [];
            var entry = siblings.FirstOrDefault(e => !e.Folder && string.Equals(e.Name, relative[(slash + 1)..], StringComparison.OrdinalIgnoreCase))
                ?? throw new SetupException($"У сетапі {id} немає файлу {relative}.");
            if (entry.Size > MaxFileSize) throw new SetupException($"Файл {relative} у сетапі {id} завеликий.");
            var local = Path.Combine(staging, name);
            remote.Download(new(folder + "/" + relative, local, entry.Size), _ => { }, cancellation);
            return local;
        }

        var (title, items) = Parse(File.ReadAllText(Fetch(Manifest, "manifest")), id);
        var changes = new List<SetupChange>();
        for (var i = 0; i < items.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var staged = Fetch(items[i].Source, i.ToString(CultureInfo.InvariantCulture));
            var target = Path.Combine(root, items[i].Target);
            var exists = File.Exists(target);
            if (!exists || !SameFile(staged, target)) changes.Add(new(items[i].Target, items[i].Note, staged, exists));
        }
        var wanted = items.Select(i => i.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = ReadState(root).Where(t => !wanted.Contains(t) && File.Exists(Path.Combine(root, t))).ToList();
        return new(id, title, items, changes, removed);
    }

    public static (string Title, List<SetupItem> Items) Parse(string text, string id)
    {
        var title = id;
        var items = new List<SetupItem>();
        var number = 0;
        foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            // A comment starts with a space and #, so # may still be a part of a file name.
            var comment = Regex.Match(line, @"\s#");
            var note = comment.Success ? line[(comment.Index + 2)..].Trim() : "";
            if (comment.Success) line = line[..comment.Index].Trim();
            if (line.StartsWith("Назва:", StringComparison.OrdinalIgnoreCase))
            {
                if (line[6..].Trim() is { Length: > 0 } name) title = name;
                continue;
            }
            var parts = line.Split("->");
            var source = parts.Length == 2 ? SafePath(parts[0]) : null;
            var destination = parts.Length == 2 ? parts[1].Trim().Replace('\\', '/') : "";
            // A destination that ends with a slash is a folder and keeps the file name.
            if (destination.EndsWith('/') && source != null) destination += source.Split('/')[^1];
            var target = SafePath(destination);
            if (source == null || target == null || Reserved(target))
                throw new SetupException($"Сетап {id}: помилка в setup.txt, рядок {number}.");
            if (items.Any(i => string.Equals(i.Target, target, StringComparison.OrdinalIgnoreCase)))
                throw new SetupException($"Сетап {id}: рядок {number} у setup.txt повторює файл {target}.");
            items.Add(new(source, target, note));
        }
        if (items.Count == 0) throw new SetupException($"Сетап {id}: у setup.txt немає жодного файлу.");
        return (title, items);
    }

    // Returns the backup folder, or null when no old file had to be saved.
    public static string? Apply(SetupPlan plan, string root, DateTime now, string? configNote = null)
    {
        var stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var backup = BackupFolder + "/setup-" + stamp;
        var old = plan.Changes.Where(c => c.Exists).Select(c => c.Target).Concat(plan.Removed).ToList();
        // Every old file is saved before the first one changes.
        foreach (var target in old)
        {
            var copy = Path.Combine(root, backup, target);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(Path.Combine(root, target), copy, true);
        }
        foreach (var change in plan.Changes) Replace(change.Staged, Path.Combine(root, change.Target));
        foreach (var target in plan.Removed) File.Delete(Path.Combine(root, target));
        SaveState(plan, root);
        RemoveOldBackups(root);

        var log = new StringBuilder();
        log.Append(now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append("  ").Append(plan.Title).Append(" (").Append(plan.Id).Append(")\n");
        if (configNote != null) log.Append("  ").Append(configNote).Append('\n');
        foreach (var line in Describe(plan)) log.Append("  ").Append(line).Append('\n');
        if (old.Count > 0) log.Append("  старі файли: ").Append(backup).Append('\n');
        File.AppendAllText(Path.Combine(root, LogFile), log.Append('\n').ToString());
        return old.Count > 0 ? backup : null;
    }

    public static IEnumerable<string> Describe(SetupPlan plan) =>
        plan.Changes.Select(c => (c.Exists ? "змінити: " : "додати: ") + c.Target + (c.Note.Length > 0 ? " (" + c.Note + ")" : ""))
            .Concat(plan.Removed.Select(t => "прибрати: " + t));

    // Remembers which files came from the setup, so the next setup can remove those it does not use.
    public static void SaveState(SetupPlan plan, string root)
    {
        var text = "# " + plan.Id + "\n" + string.Concat(plan.Items.Select(i => i.Target + "\n"));
        var path = Path.Combine(root, StateFile);
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        Directory.CreateDirectory(root);
        File.WriteAllText(path + ".partial", text);
        File.Move(path + ".partial", path, true);
    }

    static List<string> ReadState(string root)
    {
        var path = Path.Combine(root, StateFile);
        if (!File.Exists(path)) return [];
        return File.ReadAllLines(path).Where(l => !l.StartsWith('#')).Select(SafePath).OfType<string>().Where(t => !Reserved(t)).ToList();
    }

    // Accepts only a relative path that stays inside its folder.
    static string? SafePath(string value)
    {
        var path = value.Trim().Replace('\\', '/');
        if (path.Length == 0 || path.IndexOfAny([':', '*', '?', '"', '<', '>', '|', '\0']) >= 0) return null;
        return path.Split('/').Any(p => p.Trim().Length == 0 || p.Trim() is "." or "..") ? null : path;
    }

    // Configs, backups, the app's own records and the player's data are never touched by a setup.
    static bool Reserved(string target)
    {
        bool In(string folder) => target.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);
        return In(BackupFolder) || In("saves") || In("states") || In("downloads") || In("playlists")
            || target.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase) && target.Count(c => c == '/') == 1 && In("config")
            || !target.Contains('/');
    }

    static void Replace(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            File.Copy(source, temporary);
            if (!SameFile(source, temporary)) throw new IOException("Хеш записаного файлу не збігається.");
            File.Move(temporary, target, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    static bool SameFile(string first, string second)
    {
        if (new FileInfo(first).Length != new FileInfo(second).Length) return false;
        using var a = File.OpenRead(first);
        using var b = File.OpenRead(second);
        return SHA256.HashData(a).SequenceEqual(SHA256.HashData(b));
    }

    static void RemoveOldBackups(string root)
    {
        var folder = Path.Combine(root, BackupFolder);
        if (!Directory.Exists(folder)) return;
        foreach (var old in Directory.GetDirectories(folder).Where(d => Regex.IsMatch(Path.GetFileName(d), @"^setup-\d{8}-\d{6}$"))
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(BackupsToKeep))
            Directory.Delete(old, true);
    }
}
