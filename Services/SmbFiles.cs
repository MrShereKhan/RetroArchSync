using SMBLibrary;
using SMBLibrary.Client;
using System.Net;

namespace RetroArchSync;

// One SMB connection for listing folders and downloading many files.
sealed class SmbFiles : IRemoteFiles, IDisposable
{
    readonly SMB2Client client = new();
    readonly ISMBFileStore store;

    public SmbFiles(SmbConnection connection)
    {
        if (!client.Connect(IPAddress.Parse(connection.Host), SMBTransportType.DirectTCPTransport))
            throw new SmbUserException("Сервер не відповідає.", "SMB connect failed");
        try
        {
            var login = client.Login("", connection.Username, connection.Password);
            if (login != NTStatus.STATUS_SUCCESS) throw SmbClientService.SmbFailure("login", login);
            store = client.TreeConnect(connection.Share, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS) throw SmbClientService.SmbFailure("share", treeStatus);
        }
        catch
        {
            client.Disconnect();
            throw;
        }
    }

    public List<RemoteEntry>? List(string path)
    {
        var open = store.CreateFile(out var handle, out _, path.Replace('/', '\\'),
            AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, SMBLibrary.FileAttributes.Directory,
            ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateDisposition.FILE_OPEN,
            CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
        if (open is NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND) return null;
        if (open != NTStatus.STATUS_SUCCESS) throw Failure(path, open);
        try
        {
            var status = store.QueryDirectory(out var entries, handle, "*", FileInformationClass.FileDirectoryInformation);
            if (status != NTStatus.STATUS_SUCCESS && status != NTStatus.STATUS_NO_MORE_FILES) throw Failure(path, status);
            return (entries ?? []).OfType<FileDirectoryInformation>()
                .Select(e => new RemoteEntry(e.FileName, (e.FileAttributes & SMBLibrary.FileAttributes.Directory) != 0, e.EndOfFile))
                .ToList();
        }
        finally { store.CloseFile(handle); }
    }

    public void Download(SyncFile file, Action<long> progress, CancellationToken cancellation)
    {
        var open = store.CreateFile(out var handle, out _, file.Remote.Replace('/', '\\'),
            AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, SMBLibrary.FileAttributes.Normal,
            ShareAccess.Read, CreateDisposition.FILE_OPEN,
            CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
        if (open != NTStatus.STATUS_SUCCESS) throw Failure(file.Remote, open);
        var temporary = file.Local + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            using (var output = File.Create(temporary))
            {
                long offset = 0, lastUpdate = 0;
                while (offset < file.Size)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var read = store.ReadFile(out var chunk, handle, offset, (int)client.MaxReadSize);
                    if (read != NTStatus.STATUS_SUCCESS || chunk.Length == 0)
                        throw new IOException("Не вдалося дочитати файл.");
                    output.Write(chunk, 0, chunk.Length);
                    offset += chunk.Length;
                    if (Environment.TickCount64 - lastUpdate <= 250) continue;
                    progress(offset);
                    lastUpdate = Environment.TickCount64;
                }
                if (offset != file.Size) throw new IOException("Розмір файлу змінився під час копіювання.");
            }
            File.Move(temporary, file.Local, true);
        }
        finally
        {
            store.CloseFile(handle);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    static SmbUserException Failure(string path, NTStatus status) =>
        new($"Не вдалося прочитати «{path.Split('/')[^1]}» на SMB.", $"SMB files: {status}");

    public void Dispose()
    {
        store.Disconnect();
        client.Logoff();
        client.Disconnect();
    }
}
