using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Epic.Labs.Workspace.Persistence;

/// <summary>
/// Keeps Git off the MCP transport and bounds output from local checkouts.
/// </summary>
internal static class GitDiffCommand
{
    private static readonly string[] RedirectingVariables =
    [
        "GIT_DIR", "GIT_COMMON_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_NAMESPACE", "GIT_CONFIG_COUNT", "GIT_CONFIG_PARAMETERS",
        "GIT_GLOB_PATHSPECS", "GIT_NOGLOB_PATHSPECS", "GIT_ICASE_PATHSPECS"
    ];

    /// <summary>
    /// Runs a read with no pager, optional writes, or lazy object fetches.
    /// </summary>
    internal static async Task<GitDiffResult> RunAsync(string checkout, IReadOnlyList<string> arguments, int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var marker = Path.Combine(checkout, ".git");
        if (!Directory.Exists(marker) && !File.Exists(marker))
            throw new RepositoryChangesException("The registered folder is not a Git checkout root.");

        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = checkout,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var name in RedirectingVariables) start.Environment.Remove(name);
        // Prevent discovery of a parent checkout if the registered checkout disappears or its marker is invalid.
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(checkout)) ?? "";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["LC_ALL"] = "C";
        foreach (var argument in new[] { "--no-pager", "--literal-pathspecs", "-c", "core.fsmonitor=false" })
            start.ArgumentList.Add(argument);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var process = Process.Start(start)!;
            try
            {
                process.StandardInput.Close();
                var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                var (output, truncated) = await ReadAsync(process.StandardOutput.BaseStream, limit, timeout.Token);
                if (truncated) Stop(process);
                await Task.WhenAll(process.WaitForExitAsync(timeout.Token), error);
                return new(process.ExitCode, output, truncated);
            }
            finally { Stop(process); }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RepositoryChangesException("Reading changes from Git timed out. Try refreshing the file list.");
        }
        catch (Exception error) when (error is Win32Exception or IOException)
        {
            throw new RepositoryChangesException("Could not run Git. Check that Git is installed and the checkout is accessible.");
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { /* The process exited after the check. */ }
    }

    private static async Task<(string Output, bool Truncated)> ReadAsync(Stream stream, int limit, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, cancellationToken);
            if (count == 0) return (Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length), false);
            if (output.Length + count > limit) return ("", true);
            output.Write(buffer, 0, count);
        }
    }
}

/// <summary>
/// Distinguishes capped output from a Git exit code.
/// </summary>
internal sealed record GitDiffResult(int ExitCode, string Output, bool Truncated);
