#if VERIFICATION
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EchoDesk;

internal static class AnswerServiceStoreChecks
{
    private static readonly byte[] Magic = "TINGDA-ANSWER-01\n"u8.ToArray();
    private static readonly AnswerService Fixture =
        new("https://offline-vault.invalid/v1/chat/completions", "model-vault-431", "dummy-vault-value-647", true);

    internal static void Run(string folder, Action<string> log)
    {
        string root = Path.Combine(Path.GetFullPath(folder), $"service-fixture-{Guid.NewGuid():N}");
        string settings = Path.Combine(root, "settings");
        string file = Path.Combine(settings, "answer-service.dat");
        var store = new AnswerServiceStore(settings);
        try
        {
            store.Delete();
            Require(store.Load() == null && !Directory.Exists(root), "missing profile");
            Reject(() => new AnswerServiceStore(@"\\offline.invalid\test").Load(), "nonlocal path");
            Reject(() => store.Save(Fixture with { Endpoint = "http://offline-vault.invalid/v1" }), "insecure endpoint");
            Reject(() => store.Save(Fixture with { Key = "" }), "empty remote key");
            Reject(() => store.Save(Fixture with { Model = " " }), "empty model");
            Reject(() => store.Save(Fixture with { Key = Fixture.Key + "\n" }), "invalid key");
            Require(!Directory.Exists(root), "wrote unvalidated data");

            store.Save(Fixture);
            byte[] first = File.ReadAllBytes(file);
            Inspect(first);
            Require(new AnswerServiceStore(settings).Load() == Fixture, "fresh instance");
            var local = new AnswerService("http://127.0.0.1:55555/v1/chat/completions", "中文测试", "", false);
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Reject(() => store.Save(local), "overwrite while locked");
            Require(File.ReadAllBytes(file).SequenceEqual(first) && Directory.GetFiles(settings).Length == 1,
                "failed replacement changed existing file or leaked a temporary file");
            store.Save(local);
            Require(new AnswerServiceStore(settings).Load() == local && Directory.GetFiles(settings).Length == 1,
                "replaced endpoint, model, key and stream");
            store.Save(Fixture);
            byte[] saved = File.ReadAllBytes(file);

            byte[] modified = [.. saved];
            modified[^1] ^= 1;
            foreach (byte[] bad in new byte[][] { modified, saved[..^1], [.. saved, 0], new byte[35000],
                "not an answer service"u8.ToArray(), ExtraPermission() })
            {
                File.WriteAllBytes(file, bad);
                RejectAll(store);
                Require(File.ReadAllBytes(file).SequenceEqual(bad), "overwrote unreadable data");
            }
            File.WriteAllBytes(file, saved);
            CheckLinks(root, settings, file, store, log);
            Require(store.Load() == Fixture, "link test changed original");
            store.Delete();
            store.Delete();
            Require(new AnswerServiceStore(settings).Load() == null && !Directory.EnumerateFileSystemEntries(settings).Any(),
                "forget or temporary files");
            log("PASS API settings: current-user DPAPI, four fields, no plaintext, restart, locked update, malformed data, forget");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void Inspect(byte[] bytes)
    {
        foreach (string item in new[] { Fixture.Endpoint, Fixture.Model, Fixture.Key })
            Require(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(item)) < 0 &&
                    bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(item)) < 0, "plaintext connection field");
        int offset = Magic.Length + sizeof(int);
        Require(bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic) &&
            BitConverter.ToInt32(bytes, Magic.Length) == bytes.Length - offset, "unexpected envelope");
        byte[] plain = ProtectedData.Unprotect(bytes[offset..], Magic, DataProtectionScope.CurrentUser);
        try
        {
            using var doc = JsonDocument.Parse(plain);
            var fields = doc.RootElement.EnumerateObject().Select(x => x.Name).ToArray();
            Require(fields.Length == 4 && fields.ToHashSet().SetEquals(["Endpoint", "Model", "Key", "Stream"]),
                "unexpected saved fields");
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static byte[] ExtraPermission()
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(new
            { Fixture.Endpoint, Fixture.Model, Fixture.Key, Fixture.Stream, AllowProjectApi = true });
        try
        {
            byte[] data = ProtectedData.Protect(plain, Magic, DataProtectionScope.CurrentUser);
            return [.. Magic, .. BitConverter.GetBytes(data.Length), .. data];
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static void CheckLinks(string root, string settings, string file, AnswerServiceStore store, Action<string> log)
    {
        string extra = Path.Combine(root, "hardlink.dat");
        if (CreateHardLinkW(extra, file, 0))
        {
            try { RejectAll(store); }
            finally { File.Delete(extra); }
            log("PASS API settings: NTFS hard link refused");
        }
        else log("SKIP API settings hard link fixture: volume unavailable or unsupported");

        string link = Path.Combine(root, "redirected");
        try { Directory.CreateSymbolicLink(link, settings); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            log("SKIP API settings symbolic link fixture: unavailable on this account or volume");
            return;
        }
        try { RejectAll(new AnswerServiceStore(link)); }
        finally { Directory.Delete(link); }

        Directory.CreateDirectory(link);
        string alias = Path.Combine(link, "answer-service.dat");
        File.CreateSymbolicLink(alias, file);
        try { RejectAll(new AnswerServiceStore(link)); }
        finally { File.Delete(alias); }
        log("PASS API settings: symbolic directory and file links refused");
    }

    private static void RejectAll(AnswerServiceStore store)
    {
        Reject(() => store.Load(), "unsafe read");
        Reject(() => store.Save(Fixture), "unsafe replacement");
        Reject(store.Delete, "unsafe deletion");
    }

    private static void Reject(Action action, string name)
    {
        try { action(); }
        catch (InvalidDataException e)
        {
            Require(e.InnerException == null && !e.Message.Contains(Fixture.Key) && !e.Message.Contains(Fixture.Endpoint) &&
                !e.Message.Contains(Fixture.Model), "unsanitized error");
            return;
        }
        throw new InvalidOperationException("Unexpected API settings operation: " + name);
    }

    private static void Require(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("API settings fixture: " + name);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateHardLinkW(string name, string existing, nint security);
}
#endif
