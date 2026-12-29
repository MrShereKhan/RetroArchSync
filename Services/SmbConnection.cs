namespace RetroArchSync;

// ConfigFolder is the SMB folder with the .cfg files. It is empty for the root of the share.
sealed record SmbConnection(string Host, string Share, string Username, string Password, string ConfigFolder)
{
    public bool Complete => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(Share)
        && !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password);
}
