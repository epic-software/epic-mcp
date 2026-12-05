using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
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

    // Host settings carry provider tokens and the UI secret. No Git read needs them.
    private static readonly string[] HostVariablePrefixes = ["EPIC_", "MCP_"];

    // The settings of a filter driver that name a command or make a missing command fatal.
    private static readonly string[] FilterSettings = [".clean", ".smudge", ".process", ".required"];

    private const int ConfigurationLimit = 1024 * 1024;

    /// <summary>
    /// Reads which filter drivers the checkout configures for itself, so later reads can switch them off.
    /// </summary>
    /// <param name="checkout">The registered checkout root containing a Git marker.</param>
    /// <param name="cancellationToken">Cancels the configuration read.</param>
    /// <returns>The checkout with the overrides that every read on it must apply.</returns>
    /// <exception cref="RepositoryChangesException">The marker is absent, or Git cannot list the configuration.</exception>
    /// <exception cref="OperationCanceledException">The caller requests cancellation.</exception>
    /// <remarks>
    /// Status and diff run the clean command of a filter driver that the checkout's attributes select. A folder
    /// that was not cloned by its user can carry such a command in its own configuration. Drivers from the
    /// user's or the system's configuration stay active. Listing the configuration runs no command.
    /// </remarks>
    internal static async Task<GitCheckout> OpenAsync(string checkout, CancellationToken cancellationToken)
    {
        GitDiffResult listing = await ExecuteAsync(checkout, ["config", "--list", "--show-scope", "--includes", "-z"], [],
            ConfigurationLimit, cancellationToken);
        if (listing.ExitCode != 0 || listing.Truncated)
        {
            throw new RepositoryChangesException("Git could not read the configuration of this checkout. Check that the registered checkout is accessible.");
        }

        return new(checkout, CheckoutFilterOverrides(listing.Output));
    }

    /// <summary>
    /// Runs a read with no pager, optional writes, or lazy object fetches.
    /// </summary>
    /// <param name="checkout">The registered checkout as <see cref="OpenAsync"/> returned it.</param>
    /// <param name="arguments">Already separated Git command arguments; no shell interpolation is performed.</param>
    /// <param name="limit">The maximum standard-output byte count.</param>
    /// <param name="cancellationToken">Cancels the process and its output reads; the process tree is stopped on exit.</param>
    /// <returns>The Git exit code and UTF-8 output. Exceeding the byte cap discards all output and marks it truncated.</returns>
    /// <exception cref="RepositoryChangesException">The marker is absent, Git cannot start or read, or the command exceeds ten seconds.</exception>
    /// <exception cref="OperationCanceledException">The caller requests cancellation.</exception>
    /// <remarks>The ten-second timeout applies per command. Standard error is discarded rather than exposed to callers.</remarks>
    internal static Task<GitDiffResult> RunAsync(GitCheckout checkout, IReadOnlyList<string> arguments, int limit, CancellationToken cancellationToken) =>
        ExecuteAsync(checkout.Path, arguments, checkout.Overrides, limit, cancellationToken);

    private static async Task<GitDiffResult> ExecuteAsync(string checkout, IReadOnlyList<string> arguments,
        IReadOnlyList<KeyValuePair<string, string>> overrides, int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var marker = Path.Combine(checkout, ".git");
        if (!Directory.Exists(marker) && !File.Exists(marker))
        {
            throw new RepositoryChangesException("The registered folder is not a Git checkout root.");
        }

        ProcessStartInfo start = Prepare(checkout, arguments, overrides);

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
    /// <param name="overrides">Configuration that takes precedence over the checkout's own, or null for none.</param>
    /// <returns>Start information with redirected streams, no shell and no window.</returns>
    /// <remarks>
    /// Removes environment variables that redirect Git to another repository or inject configuration, and the
    /// host's own settings, which include provider tokens. Stops discovery above the checkout, and disables the
    /// pager, prompts, optional locks, lazy fetches, the file-monitor hook and signature display, which would
    /// start the signature program the checkout configures. The caller starts and owns the process.
    /// </remarks>
    internal static ProcessStartInfo Prepare(string checkout, IReadOnlyList<string> arguments,
        IReadOnlyList<KeyValuePair<string, string>>? overrides = null)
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

        foreach (string name in start.Environment.Keys.Where(IsHostVariable).ToArray())
        {
            start.Environment.Remove(name);
        }

        // Prevent discovery of a parent checkout if the registered checkout disappears or its marker is invalid.
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(checkout)) ?? "";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["LC_ALL"] = "C";
        if (overrides is { Count: > 0 })
        {
            // The numbered form carries a driver name with any character. The inherited count was removed above.
            start.Environment["GIT_CONFIG_COUNT"] = overrides.Count.ToString(CultureInfo.InvariantCulture);
            for (var i = 0; i < overrides.Count; i++)
            {
                var index = i.ToString(CultureInfo.InvariantCulture);
                start.Environment["GIT_CONFIG_KEY_" + index] = overrides[i].Key;
                start.Environment["GIT_CONFIG_VALUE_" + index] = overrides[i].Value;
            }
        }

        foreach (string argument in new[] { "--no-pager", "--literal-pathspecs", "-c", "core.fsmonitor=false", "-c", "log.showSignature=false" })
        {
            start.ArgumentList.Add(argument);
        }

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    private static bool IsHostVariable(string name) =>
        HostVariablePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    // The listing is scope, NUL, key, line feed, value, NUL. A setting without a value has no line feed.
    private static KeyValuePair<string, string>[] CheckoutFilterOverrides(string listing)
    {
        var drivers = new SortedSet<string>(StringComparer.Ordinal);
        string[] fields = listing.Split('\0');
        for (var i = 0; i + 1 < fields.Length; i += 2)
        {
            if (fields[i] is not ("local" or "worktree"))
            {
                continue;
            }

            string key = fields[i + 1].Split('\n', 2)[0];
            string? setting = FilterSettings.FirstOrDefault(suffix => key.EndsWith(suffix, StringComparison.Ordinal));
            if (setting is not null && key.StartsWith("filter.", StringComparison.Ordinal) && key.Length > 7 + setting.Length)
            {
                drivers.Add(key[7..^setting.Length]);
            }
        }

        // An empty command leaves content unchanged. Without "required" Git does not treat that as a failure.
        return [.. drivers.SelectMany(driver => new KeyValuePair<string, string>[]
        {
            new($"filter.{driver}.clean", ""), new($"filter.{driver}.smudge", ""),
            new($"filter.{driver}.process", ""), new($"filter.{driver}.required", "false")
        })];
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

/// <summary>
/// Pairs a registered checkout with the configuration that keeps its own filter drivers from running.
/// </summary>
/// <param name="Path">The checkout root.</param>
/// <param name="Overrides">Settings that take precedence over the checkout's configuration on every read.</param>
internal sealed record GitCheckout(string Path, IReadOnlyList<KeyValuePair<string, string>> Overrides);
