using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace EchoDesk;

// One opt-in connection per Windows account, separate from chat archives and
// appearance. The on-disk contract must not grow with Options or AnswerService.
internal sealed class AnswerServiceStore(string directory)
{
    private sealed record Entry(string Endpoint, string Model, string Key, bool Stream);
    private static readonly byte[] Magic = "TINGDA-ANSWER-01\n"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 3
    };

    private const int MaxBytes = 32768;
    private const FileAttributes Unsafe = FileAttributes.ReparsePoint | FileAttributes.Offline |
        (FileAttributes)0x00440000; // FILE_ATTRIBUTE_RECALL_ON_OPEN / RECALL_ON_DATA_ACCESS
    private readonly string folder = LocalFolder(directory);
    private string FileName => Path.Combine(folder, "answer-service.dat");

    internal AnswerService? Load()
    {
        try { return Read(); }
        catch (Exception e) when (Expected(e)) { throw Unreadable(); }
    }

    internal void Save(AnswerService service)
    {
        Validate(service);
        string? temporary = null;
        try
        {
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(
                new Entry(service.Endpoint, service.Model, service.Key, service.Stream), Json);
            byte[] encrypted;
            try { encrypted = ProtectedData.Protect(plain, Magic, DataProtectionScope.CurrentUser); }
            finally { CryptographicOperations.ZeroMemory(plain); }
            if (encrypted.Length > MaxBytes) throw new InvalidDataException("接口配置过长，未保存。");

            if (!FolderExists()) Directory.CreateDirectory(folder);
            if (!FolderExists()) throw Unreadable();
            string stage = Path.Combine(folder, $".answer-{Guid.NewGuid():N}.tmp");
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temporary = stage;
                output.Write(Magic);
                output.Write(BitConverter.GetBytes(encrypted.Length));
                output.Write(encrypted);
                output.Flush(flushToDisk: true);
            }
            // Never replace an unreadable or foreign file. With no prior entry,
            // forbid replacing any file created between this check and the move.
            bool replace = Read() != null;
            File.Move(stage, FileName, overwrite: replace);
            temporary = null;
        }
        catch (Exception e) when (Expected(e)) { throw new InvalidDataException("未能加密保存接口配置，请检查本机配置目录和当前 Windows 账户。"); }
        finally
        {
            if (temporary != null)
            {
                try { File.Delete(temporary); }
                catch (Exception e) when (Expected(e)) { /* staged data is already encrypted */ }
            }
        }
    }

    internal void Delete()
    {
        try { if (Read() != null) File.Delete(FileName); }
        catch (Exception e) when (Expected(e)) { throw new InvalidDataException("未能移除本机保存的接口配置，请检查文件权限。"); }
    }

    private AnswerService? Read()
    {
        if (!FolderExists()) return null;
        string path = FileName;
        try
        {
            if ((File.GetAttributes(path) & (Unsafe | FileAttributes.Directory)) != 0) throw Unreadable();
        }
        catch (FileNotFoundException) { return null; }
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        // NTFS hard links do not have the ReparsePoint attribute.
        if (!GetFileInformationByHandleEx(input.SafeFileHandle, FileStandardInfo, out var info, Marshal.SizeOf<StandardInfo>())
            || info.NumberOfLinks != 1 || info.DeletePending != 0 || info.Directory != 0) throw Unreadable();

        Span<byte> prefix = stackalloc byte[Magic.Length + sizeof(int)];
        input.ReadExactly(prefix);
        int size = BitConverter.ToInt32(prefix[Magic.Length..]);
        if (!prefix[..Magic.Length].SequenceEqual(Magic) || size is <= 0 or > MaxBytes ||
            size != input.Length - prefix.Length) throw Unreadable();
        byte[] encrypted = new byte[size];
        input.ReadExactly(encrypted);
        byte[] plain = ProtectedData.Unprotect(encrypted, Magic, DataProtectionScope.CurrentUser);
        try
        {
            var entry = JsonSerializer.Deserialize<Entry>(plain, Json) ?? throw Unreadable();
            var service = new AnswerService(entry.Endpoint, entry.Model, entry.Key, entry.Stream);
            Validate(service);
            return service;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static void Validate(AnswerService service)
    {
        if (service is not { Endpoint.Length: <= 1024, Model.Length: <= 120, Key.Length: <= 2048 } ||
            service.Endpoint.Any(char.IsControl) || service.Model.Any(char.IsControl) ||
            OnlineAnswer.Validate(new Options(Remote: true, Endpoint: service.Endpoint,
                Model: service.Model, Key: service.Key, Stream: service.Stream)) != null)
            throw new InvalidDataException("接口配置无效，请检查地址、模型名称和密钥。");
    }

    private static string LocalFolder(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) throw Unreadable();
            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\") || full.AsSpan(2).Contains(':') ||
                new DriveInfo(Path.GetPathRoot(full)!).DriveType == DriveType.Network) throw Unreadable();
            return full;
        }
        catch (Exception e) when (Expected(e)) { throw Unreadable(); }
    }

    private bool FolderExists()
    {
        // Inspect each parent before touching a descendant that may be redirected.
        var parts = new Stack<DirectoryInfo>();
        for (var d = new DirectoryInfo(folder); d != null; d = d.Parent) parts.Push(d);
        foreach (var part in parts)
        {
            try
            {
                if ((File.GetAttributes(part.FullName) & (Unsafe | FileAttributes.Directory)) != FileAttributes.Directory)
                    throw Unreadable();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
        }
        return true;
    }

    private const int FileStandardInfo = 1;
    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo
    {
        internal long AllocationSize, EndOfFile;
        internal uint NumberOfLinks;
        internal byte DeletePending, Directory;
    }
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out StandardInfo info, int size);

    // Never surface JSON, URI, filesystem or DPAPI exception details to the UI.
    private static bool Expected(Exception e) => e is IOException or UnauthorizedAccessException or SecurityException
        or CryptographicException or JsonException or ArgumentException or NotSupportedException;
    private static InvalidDataException Unreadable() =>
        new("无法读取接口配置，请确认使用原来的 Windows 账户，且文件完整并保存在本机普通文件夹中。");
}
