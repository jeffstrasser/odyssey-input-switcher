using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ConnectedDisplayInputSelector;

internal sealed class MonitorCommunicationLog(string path)
{
    internal const long MaximumFileBytes = 2 * 1024 * 1024;
    private readonly object sync = new();
    private bool enabled;
    private Exception? failure;
    internal string FilePath { get; } = path;
    internal string PreviousFilePath => FilePath + ".previous";
    internal Exception? Failure { get { lock (sync) return failure; } }
    internal bool Enabled
    {
        get { lock (sync) return enabled; }
        set { lock (sync) { enabled = value; failure = null; } }
    }

    internal T Invoke<T>(string monitor, string? identity, string operation, string? request,
        Func<T> call, Func<T, string> reply)
    {
        if (!Enabled)
            return call();
        var started = DateTimeOffset.UtcNow;
        var elapsed = Stopwatch.StartNew();
        T result;
        try { result = call(); }
        catch (Exception error)
        {
            Record(started, elapsed.Elapsed.TotalMilliseconds, monitor, identity, operation, request, null, error);
            throw;
        }
        Record(started, elapsed.Elapsed.TotalMilliseconds, monitor, identity, operation, request, reply(result), null);
        return result;
    }

    private void Record(DateTimeOffset started, double milliseconds, string monitor, string? identity,
        string operation, string? request, string? reply, Exception? error)
    {
        lock (sync)
        {
            if (!enabled)
                return;
            try
            {
                var entry = new
                {
                    StartedUtc = started,
                    DurationMilliseconds = milliseconds,
                    Monitor = Limit(monitor, 256),
                    MonitorIdentity = Limit(identity, 1024),
                    Operation = Limit(operation, 80),
                    Request = Limit(request, 256),
                    Reply = Limit(reply, 16384),
                    ReplyTruncated = reply?.Length > 16384,
                    Success = error is null,
                    Error = Limit(error?.Message, 2048),
                    ErrorCode = error is Win32Exception native ? native.NativeErrorCode : error?.HResult
                };
                byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry) + "\n");
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length + bytes.Length > MaximumFileBytes)
                    File.Move(FilePath, PreviousFilePath, overwrite: true);
                using var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
                stream.Write(bytes);
            }
            catch (Exception logError) when (logError is IOException or UnauthorizedAccessException or
                System.Security.SecurityException)
            {
                // Logging failure must never replace a monitor result or prevent the requested command.
                failure = logError;
                enabled = false;
                Trace.TraceError("Detailed monitor logging stopped: {0}", logError.Message);
            }
        }
    }

    private static string? Limit(string? value, int length) =>
        value?.Length > length ? value[..length] : value;
}
