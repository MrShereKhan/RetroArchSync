namespace RetroArchSync;

sealed record SmbConnection(string Host, string Share, string Username, string Password, string Path)
{
    public bool Complete => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(Share)
        && !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password) && !string.IsNullOrWhiteSpace(Path);
}
