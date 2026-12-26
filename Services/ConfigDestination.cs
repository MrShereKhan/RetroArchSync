namespace RetroArchSync;

sealed record ConfigDestination(string DirectoryPath, string FileName)
{
    public static ConfigDestination Default => new("/storage/emulated/0/RetroArch/config", "RetroArch-master.cfg");

    public string NormalizedDirectory
    {
        get
        {
            var path = DirectoryPath.Trim().Replace('\\', '/');
            if (path == "/sdcard" || path.StartsWith("/sdcard/", StringComparison.Ordinal))
                path = "/storage/emulated/0" + path[7..];
            try { return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path).TrimEnd('/') : ""; }
            catch (Exception) { return ""; }
        }
    }

    public bool Valid => NormalizedDirectory.StartsWith("/storage/", StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(FileName) && FileName is not "." and not ".."
        && !FileName.Contains('/') && !FileName.Contains('\\') && !FileName.Contains('\0');

    public string FullPath => Valid ? Path.Combine(NormalizedDirectory, FileName) : "";

    public string? DocumentId
    {
        get
        {
            var path = NormalizedDirectory;
            const string primary = "/storage/emulated/0";
            if (path == primary) return "primary:";
            if (path.StartsWith(primary + "/", StringComparison.Ordinal)) return "primary:" + path[(primary.Length + 1)..];
            if (!path.StartsWith("/storage/", StringComparison.Ordinal)) return null;
            var parts = path[9..].Split('/', 2);
            return parts.Length == 2 ? parts[0] + ":" + parts[1] : null;
        }
    }
}
