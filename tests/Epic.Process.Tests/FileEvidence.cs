using System.Threading.Channels;

namespace Epic.Process.Tests;

/// <summary>
/// Uses filesystem completion events rather than sleeping while a child process writes evidence.
/// </summary>
internal static class FileEvidence
{
    internal static async Task<string[]> WaitForLinesAsync(string path, int count, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var changes = Channel.CreateUnbounded<bool>();
        using var watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path))
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        watcher.Changed += (_, _) => changes.Writer.TryWrite(true);
        watcher.Created += (_, _) => changes.Writer.TryWrite(true);
        watcher.EnableRaisingEvents = true;
        changes.Writer.TryWrite(true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await foreach (var _ in changes.Reader.ReadAllAsync(timeout.Token))
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                var text = await reader.ReadToEndAsync(timeout.Token);
                var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length >= count)
                {
                    return lines;
                }
            }
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The test harness timed out waiting for {count} lines in {path}.", error);
        }

        throw new InvalidOperationException("Evidence channel ended.");
    }
}
