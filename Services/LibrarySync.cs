namespace RetroArchSync;

sealed record RemoteEntry(string Name, bool Folder, long Size);
sealed record SyncFile(string Remote, string Local, long Size);
sealed record SyncProgress(string File, long Bytes, long Size, int Done, int Total);

interface IRemoteFiles
{
    // Returns null when the folder does not exist.
    List<RemoteEntry>? List(string path);
    void Download(SyncFile file, Action<long> progress, CancellationToken cancellation);
}

sealed record PlatformPlan(string Platform, string Folder, RetroSystem? System,
    List<SyncFile> Games, List<SyncFile> Covers, List<string> Extra, bool PlaylistChanges)
{
    public bool Empty => Games.Count + Covers.Count + Extra.Count == 0 && !PlaylistChanges;
}

// Makes the platform folders on the TV match SMB: games, covers and the RetroArch playlist.
static class LibrarySync
{
    // Compares only. Nothing on the TV changes here.
    public static List<PlatformPlan> Compare(IRemoteFiles remote, string[] platforms, string destination, string root, CancellationToken cancellation)
    {
        var plans = new List<PlatformPlan>();
        foreach (var platform in platforms)
        {
            if (!SafeName(platform)) throw new IOException("Некоректна назва платформи.");
            var folder = Path.Combine(destination, platform);
            var system = RetroSystem.Find(platform);
            var all = Scan(remote, "ROMs/" + platform, folder, cancellation);
            var covers = system == null ? []
                : Scan(remote, "Covers/" + platform, Path.Combine(root, "thumbnails", system.Name, "Named_Boxarts"), cancellation)
                    .Where(f => f.Local.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ToList();

            // Android storage ignores case, so names that differ only by case are the same file.
            var wanted = all.Select(f => f.Local).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var local = LocalGames(folder);
            // An empty or missing SMB folder is more likely a mistake than a wish to remove every game.
            var extra = all.Any(f => RetroSystem.IsGameFile(f.Local)) ? local.Where(f => !wanted.Contains(f)).ToList() : [];
            var after = all.Select(f => f.Local).Concat(local.Except(extra)).Distinct(StringComparer.OrdinalIgnoreCase);
            var playable = system == null ? [] : after.Where(system.Plays).ToList();
            plans.Add(new(platform, folder, system, all.Where(Outdated).ToList(), covers.Where(Outdated).ToList(), extra,
                system != null && playable.Count > 0 && !PlaylistService.UpToDate(root, system, playable)));
        }
        return plans;
    }

    // Old files are removed only after every new file has arrived.
    public static void Apply(IRemoteFiles remote, List<PlatformPlan> plans, bool removeExtra, string root, string? package,
        Action<SyncProgress> progress, CancellationToken cancellation)
    {
        var files = plans.SelectMany(p => p.Games.Concat(p.Covers)).ToList();
        for (var i = 0; i < files.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var file = files[i];
            var done = i + 1;
            var name = Path.GetFileName(file.Local);
            Directory.CreateDirectory(Path.GetDirectoryName(file.Local)!);
            progress(new(name, 0, file.Size, done, files.Count));
            remote.Download(file, bytes => progress(new(name, bytes, file.Size, done, files.Count)), cancellation);
        }
        cancellation.ThrowIfCancellationRequested();
        foreach (var plan in plans)
        {
            if (removeExtra) foreach (var file in plan.Extra) File.Delete(file);
            if (plan.System is not { } system) continue;
            var games = LocalGames(plan.Folder).Where(system.Plays).ToList();
            if (games.Count > 0 && !PlaylistService.UpToDate(root, system, games))
                PlaylistService.Write(root, system, plan.Folder, games, package);
        }
    }

    static bool Outdated(SyncFile file) => !File.Exists(file.Local) || new FileInfo(file.Local).Length != file.Size;

    static List<string> LocalGames(string folder) => Directory.Exists(folder)
        ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(RetroSystem.IsGameFile).ToList() : [];

    static List<SyncFile> Scan(IRemoteFiles remote, string path, string local, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var files = new List<SyncFile>();
        foreach (var entry in remote.List(path) ?? [])
        {
            if (!SafeName(entry.Name) || entry.Name.StartsWith('.')) continue;
            var source = path + "/" + entry.Name;
            var target = Path.Combine(local, entry.Name);
            if (entry.Folder) files.AddRange(Scan(remote, source, target, cancellation));
            else files.Add(new(source, target, entry.Size));
        }
        return files;
    }

    static bool SafeName(string? name) => !string.IsNullOrWhiteSpace(name)
        && name is not "." and not ".." && !name.Contains('/') && !name.Contains('\\') && !name.Contains('\0');
}
