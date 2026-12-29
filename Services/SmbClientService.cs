using SMBLibrary;
using SMBLibrary.Client;
using System.Net;

namespace RetroArchSync;

sealed class SmbUserException : Exception
{
    public string Diagnostic { get; }
    public SmbUserException(string message, string diagnostic) : base(message) => Diagnostic = diagnostic;
}

static class SmbClientService
{
    public static List<(string Name, bool Folder)> ListDirectory(SmbConnection connection, string path)
    {
        var client = new SMB2Client();
        if (!client.Connect(IPAddress.Parse(connection.Host), SMBTransportType.DirectTCPTransport))
            throw new SmbUserException("Сервер не відповідає.", "SMB connect failed");
        try
        {
            var login = client.Login("", connection.Username, connection.Password);
            if (login != NTStatus.STATUS_SUCCESS) throw SmbFailure("login", login);
            var store = client.TreeConnect(connection.Share, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS) throw SmbFailure("share", treeStatus);
            try
            {
                var open = store.CreateFile(out var handle, out _, path.Replace('/', '\\'),
                    AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, SMBLibrary.FileAttributes.Directory,
                    ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateDisposition.FILE_OPEN,
                    CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                if (open != NTStatus.STATUS_SUCCESS) throw SmbFailure("file", open);
                try
                {
                    var result = new List<(string, bool)>();
                    // QueryDirectory collects the entries and may return NO_MORE_FILES
                    // after the final page, while still supplying the collected list.
                    var status = store.QueryDirectory(out var entries, handle, "*", FileInformationClass.FileDirectoryInformation);
                    if (status != NTStatus.STATUS_SUCCESS && status != NTStatus.STATUS_NO_MORE_FILES)
                        throw SmbFailure("file", status);
                    if (entries != null)
                    {
                        foreach (var entry in entries.OfType<FileDirectoryInformation>())
                            if (entry.FileName != "." && entry.FileName != "..")
                                result.Add((entry.FileName, (entry.FileAttributes & SMBLibrary.FileAttributes.Directory) != 0));
                    }
                    return result;
                }
                finally { store.CloseFile(handle); }
            }
            finally { store.Disconnect(); }
        }
        finally { client.Logoff(); client.Disconnect(); }
    }

    internal static SmbUserException SmbFailure(string stage, NTStatus code)
    {
        var message = (stage, code.ToString()) switch
        {
            ("login", _) => "Сервер не прийняв вхід. Перевір користувача й пароль.",
            ("share", "STATUS_ACCESS_DENIED") => "Немає доступу до ресурсу. Перевір права користувача.",
            ("share", "STATUS_BAD_NETWORK_NAME") => "Ресурс не знайдено. Перевір його назву.",
            ("share", _) => "Не вдалося відкрити ресурс. Перевір назву й права доступу.",
            ("file", "STATUS_ACCESS_DENIED") => "Немає доступу до файлу. Перевір права читання.",
            ("file", _) => "Файл конфіга недоступний. Перевір його шлях.",
            _ => "Не вдалося прочитати конфіг. Перевір доступ до файлу."
        };
        return new SmbUserException(message, $"SMB {stage}: {code}");
    }

    public static void ProbeSmb(string host, string shareName, string username, string password)
    {
        var client = new SMB2Client();
        if (!client.Connect(IPAddress.Parse(host), SMBTransportType.DirectTCPTransport))
            throw new SmbUserException("Сервер не відповідає. Перевір адресу й мережу.", "SMB connect failed");
        try
        {
            var login = client.Login("", username, password);
            if (login != NTStatus.STATUS_SUCCESS) throw SmbFailure("login", login);
            var store = client.TreeConnect(shareName, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS) throw SmbFailure("share", treeStatus);
            store.Disconnect();
        }
        finally { client.Logoff(); client.Disconnect(); }
    }

    public static byte[] DownloadSmb(string host, string share, string path, string username, string password)
    {
        var client = new SMB2Client();
        if (!client.Connect(IPAddress.Parse(host), SMBTransportType.DirectTCPTransport))
            throw new SmbUserException("Сервер не відповідає. Перевір адресу й мережу.", "SMB connect failed");
        try
        {
            var login = client.Login("", username, password);
            if (login != NTStatus.STATUS_SUCCESS) throw SmbFailure("login", login);
            var store = client.TreeConnect(share, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS) throw SmbFailure("share", treeStatus);
            try
            {
                var normalizedPath = path.Replace('/', '\\');
                var open = store.CreateFile(out var handle, out _, normalizedPath, AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE,
                    SMBLibrary.FileAttributes.Normal, ShareAccess.Read, CreateDisposition.FILE_OPEN,
                    CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                if (open != NTStatus.STATUS_SUCCESS) throw SmbFailure("file", open);
                try
                {
                    using var output = new MemoryStream(); long offset = 0;
                    while (true)
                    {
                        var read = store.ReadFile(out var chunk, handle, offset, (int)client.MaxReadSize);
                        if (read == NTStatus.STATUS_END_OF_FILE) break;
                        if (read != NTStatus.STATUS_SUCCESS) throw SmbFailure("read", read);
                        if (chunk.Length == 0) break;
                        output.Write(chunk, 0, chunk.Length); offset += chunk.Length;
                        if (output.Length > 8 * 1024 * 1024) throw new Exception("Файл конфіга завеликий (понад 8 МБ).");
                    }
                    if (output.Length == 0) throw new Exception("Файл конфіга порожній.");
                    return output.ToArray();
                }
                finally { store.CloseFile(handle); }
            }
            finally { store.Disconnect(); }
        }
        finally { client.Logoff(); client.Disconnect(); }
    }

}
