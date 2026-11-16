using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Epic.Workspace;

namespace Epic.Infra.Git;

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
    /// <param name="checkout">The registered checkout root containing a Git marker.</param>
    /// <param name="arguments">Already separated Git command arguments; no shell interpolation is performed.</param>
    /// <param name="limit">The maximum standard-output byte count.</param>
    /// <param name="cancellationToken">Cancels the process and its output reads; the process tree is stopped on exit.</param>
    /// <returns>The Git exit code and UTF-8 output. Exceeding the byte cap discards all output and marks it truncated.</returns>
    /// <exception cref="RepositoryChangesException">The marker is absent, Git cannot start or read, or the command exceeds ten seconds.</exception>
    /// <exception cref="OperationCanceledException">The caller requests cancellation.</exception>
    /// <remarks>The ten-second timeout applies per command. Standard error is discarded rather than exposed to callers.</remarks>
    internal static async Task<GitDiffResult> RunAsync(string checkout, IReadOnlyList<string> arguments, int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var marker = Path.Combine(checkout, ".git");
        if (!Directory.Exists(marker) && !File.Exists(marker))
        {
            throw new RepositoryChangesException("The registered folder is not a Git checkout root.");
        }

        ProcessStartInfo start = Prepare(checkout, arguments);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using Process process = Process.Start(start)!;
            try
            {
                process.StandardInput.Close();
                Task error = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                (string? output, bool truncated) = await ReadAsync(process.StandardOutput.BaseStream, limit, timeout.Token);
                if (truncated)
                {
                    Stop(process);
                }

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

    /// <summary>
    /// Prepares the one hardened Git start that every read on a registered checkout shares.
    /// </summary>
    /// <param name="checkout">The checkout root that becomes the working directory.</param>
    /// <param name="arguments">Already separated Git command arguments; no shell interpolation is performed.</param>
    /// <returns>Start information with redirected streams, no shell and no window.</returns>
    /// <remarks>
    /// Removes environment variables that redirect Git to another repository or inject configuration,
    /// stops discovery above the checkout, and disables the pager, prompts, optional locks, lazy
    /// fetches and the file-monitor hook. The caller starts and owns the process.
    /// </remarks>
    internal static ProcessStartInfo Prepare(string checkout, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = checkout,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string name in RedirectingVariables)
        {
            start.Environment.Remove(name);
        }

        // Prevent discovery of a parent checkout if the registered checkout disappears or its marker is invalid.
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(checkout)) ?? "";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["LC_ALL"] = "C";
        foreach (string argument in new[] { "--no-pager", "--literal-pathspecs", "-c", "core.fsmonitor=false" })
        {
            start.ArgumentList.Add(argument);
        }

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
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
            if (count == 0)
            {
                return (Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length), false);
            }

            if (output.Length + count > limit)
            {
                return ("", true);
            }

            output.Write(buffer, 0, count);
        }
    }
}

/// <summary>
/// Distinguishes capped output from a Git exit code.
/// </summary>
internal sealed record GitDiffResult(int ExitCode, string Output, bool Truncated);
