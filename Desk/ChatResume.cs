using System.IO;

namespace EchoDesk;

// This separate current-user DPAPI block never contains titles, API settings or
// chat text. The absence of a marker cannot reopen an old manually saved chat.
internal sealed record ChatResume(bool Enabled = true, Guid Last = default);
internal sealed class AutoSaveDisabled() : IOException("另一窗口已关闭自动保存。");
internal sealed class ChatConflict() : IOException("另一窗口已更改或删除此聊天，按 Ctrl+S 可另存副本。");

internal sealed partial class ChatArchive
{
    // Only the short ownership check and atomic rename are serialized between
    // instances. Building large documents and encrypting the body stay outside.
    private sealed class CommitLock : IDisposable
    {
        private readonly Mutex mutex = new(false, @"Local\TTtangtangTT.Tingda.ChatCommit.1");
        internal CommitLock()
        {
            try
            {
                if (mutex.WaitOne(TimeSpan.FromSeconds(5))) return;
            }
            catch (AbandonedMutexException) { return; }
            mutex.Dispose();
            throw new IOException("聊天目录正忙，请稍后再试。");
        }

        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    private static readonly byte[] ResumePurpose = "Tingda.Chat.1.Resume"u8.ToArray();
    private string ResumePath => Path.Combine(folder, "session.bin");

    internal ChatResume ReadResume(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!FolderExists()) return new();
        try
        {
            using var f = Open(ResumePath);
            if (f.Length is <= 0 or > MaxHeader) throw Invalid();
            var state = ReadBlock<ChatResume>(f, (int)f.Length, ResumePurpose, ct);
            if (!state.Enabled && state.Last != Guid.Empty) throw Invalid();
            return state;
        }
        catch (FileNotFoundException) { return new(); }
    }

    internal void WriteResume(ChatResume state, CancellationToken ct, bool explicitChange = false)
    {
        if (!state.Enabled && state.Last != Guid.Empty) throw Invalid();
        using var commit = new CommitLock();
        var previous = ReadResume(ct);
        if (!explicitChange && !previous.Enabled) throw new AutoSaveDisabled();
        if (state == previous) return;
        byte[] data = Protect(state, ResumePurpose, MaxHeader, ct);
        if (!FolderExists()) Directory.CreateDirectory(folder);
        string stage = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(data);
                stream.Flush(true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(stage, ResumePath, true);
            created = false;
        }
        finally { if (created) File.Delete(stage); }
    }
}
