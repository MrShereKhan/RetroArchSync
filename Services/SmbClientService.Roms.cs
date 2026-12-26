using SMBLibrary;
using SMBLibrary.Client;
using System.Net;

namespace RetroArchSync;

sealed record RomCopyProgress(string File, long Bytes, long Size, int Copied, int Skipped);

static partial class SmbClientService
{
    static List<(string Name, bool Folder, long Size)> ReadRomDirectory(ISMBFileStore store, string path)
    {
        var open = store.CreateFile(out var handle, out _, path.Replace('/', '\\'),
            AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, SMBLibrary.FileAttributes.Directory,
            ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateDisposition.FILE_OPEN,
            CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
        if (open != NTStatus.STATUS_SUCCESS) throw SmbFailure("file", open);
        try
        {
            var status = store.QueryDirectory(out var entries, handle, "*", FileInformationClass.FileDirectoryInformation);
            if (status != NTStatus.STATUS_SUCCESS && status != NTStatus.STATUS_NO_MORE_FILES)
                throw SmbFailure("file", status);
            return (entries ?? []).OfType<FileDirectoryInformation>()
                .Where(e => IsSafeRomName(e.FileName))
                .Select(e => (e.FileName, (e.FileAttributes & SMBLibrary.FileAttributes.Directory) != 0, e.EndOfFile))
                .ToList();
        }
        finally { store.CloseFile(handle); }
    }

    static bool IsSafeRomName(string? name) => !string.IsNullOrWhiteSpace(name)
        && name is not "." and not ".." && !name.Contains('/') && !name.Contains('\\') && !name.Contains('\0');

    public static (int Copied, int Skipped) CopyRoms(SmbConnection connection, string[] platforms,
        string destination, Action<RomCopyProgress> progress, CancellationToken cancellation)
    {
        var client = new SMB2Client();
        if (!client.Connect(IPAddress.Parse(connection.Host), SMBTransportType.DirectTCPTransport))
            throw new SmbUserException("Сервер не відповідає.", "SMB connect failed");
        int copied = 0, skipped = 0;
        try
        {
            var login = client.Login("", connection.Username, connection.Password);
            if (login != NTStatus.STATUS_SUCCESS) throw SmbFailure("login", login);
            var store = client.TreeConnect(connection.Share, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS) throw SmbFailure("share", treeStatus);
            try
            {
                void CopyDirectory(string remote, string local)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(local);
                    foreach (var entry in ReadRomDirectory(store, remote))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var source = remote + "/" + entry.Name;
                        var target = Path.Combine(local, entry.Name);
                        if (entry.Folder) { CopyDirectory(source, target); continue; }
                        if (File.Exists(target) && new FileInfo(target).Length == entry.Size)
                        {
                            skipped++;
                            progress(new(source, entry.Size, entry.Size, copied, skipped));
                            continue;
                        }
                        var open = store.CreateFile(out var handle, out _, source.Replace('/', '\\'),
                            AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, SMBLibrary.FileAttributes.Normal,
                            ShareAccess.Read, CreateDisposition.FILE_OPEN,
                            CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                        if (open != NTStatus.STATUS_SUCCESS) throw SmbFailure("file", open);
                        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
                        try
                        {
                            using (var output = File.Create(temporary))
                            {
                                long offset = 0;
                                long lastUpdate = 0;
                                while (offset < entry.Size)
                                {
                                    cancellation.ThrowIfCancellationRequested();
                                    var read = store.ReadFile(out var chunk, handle, offset, (int)client.MaxReadSize);
                                    if (read != NTStatus.STATUS_SUCCESS || chunk.Length == 0)
                                        throw new IOException("Не вдалося дочитати ROM.");
                                    output.Write(chunk, 0, chunk.Length);
                                    offset += chunk.Length;
                                    if (Environment.TickCount64 - lastUpdate > 250)
                                    {
                                        progress(new(source, offset, entry.Size, copied, skipped));
                                        lastUpdate = Environment.TickCount64;
                                    }
                                }
                                if (offset != entry.Size) throw new IOException("Розмір ROM змінився під час копіювання.");
                            }
                            File.Move(temporary, target, true);
                            copied++;
                            progress(new(source, entry.Size, entry.Size, copied, skipped));
                        }
                        finally
                        {
                            store.CloseFile(handle);
                            if (File.Exists(temporary)) File.Delete(temporary);
                        }
                    }
                }
                foreach (var platform in platforms)
                {
                    if (!IsSafeRomName(platform)) throw new IOException("Некоректна назва платформи.");
                    CopyDirectory("ROMs/" + platform, Path.Combine(destination, platform));
                }
                return (copied, skipped);
            }
            finally { store.Disconnect(); }
        }
        finally { client.Logoff(); client.Disconnect(); }
    }
}
