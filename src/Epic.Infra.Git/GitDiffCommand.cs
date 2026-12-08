using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Epic.Reviews.Contracts.PullRequests;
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
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_NAMESPACE", "GIT_CONFIG", "GIT_CONFIG_COUNT", "GIT_CONFIG_PARAMETERS",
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
            ConfigurationLimit, null, ChangesFailure, cancellationToken).ConfigureAwait(false);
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
    /// <param name="acceptedExitCodes">Exit codes that the caller expects, or null to accept only zero.</param>
    /// <param name="cancellationToken">Cancels the process and its output reads; the process tree is stopped on exit.</param>
    /// <param name="allowTruncation">True when reaching the byte limit is an expected result for the caller.</param>
    /// <param name="strictUtf8">Rejects output whose filenames could otherwise decode to different paths.</param>
    /// <returns>The exit code, bounded output and classified failure if Git returned an unexpected exit code.</returns>
    /// <exception cref="RepositoryChangesException">The marker is absent, Git cannot start or read, or the command exceeds ten seconds.</exception>
    /// <exception cref="OperationCanceledException">The caller requests cancellation.</exception>
    internal static Task<GitDiffResult> RunAsync(GitCheckout checkout, IReadOnlyList<string> arguments, int limit,
        IReadOnlySet<int>? acceptedExitCodes, CancellationToken cancellationToken, bool allowTruncation = false, bool strictUtf8 = false) =>
        ExecuteAsync(checkout.Path, arguments, checkout.Overrides, limit, acceptedExitCodes, ChangesFailure, cancellationToken, allowTruncation, strictUtf8);

    /// <summary>
    /// Resolves an origin with the same bounded pipes and process settings used for checkout reads.
    /// </summary>
    internal static async Task<string> ReadOriginAsync(string checkout, CancellationToken cancellationToken)
    {
        const int originLimit = 8192;
        GitDiffResult result = await ExecuteAsync(checkout, ["remote", "get-url", "origin"], [],
            originLimit, null, OriginFailure, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.Truncated || result.Reason != GitFailureReason.None)
        {
            throw OriginFailure(result.Reason);
        }

        return result.Output.Trim();
    }

    private static async Task<GitDiffResult> ExecuteAsync(string checkout, IReadOnlyList<string> arguments,
        IReadOnlyList<KeyValuePair<string, string>> overrides, int limit, IReadOnlySet<int>? acceptedExitCodes,
        Func<GitFailureReason, Exception> failure, CancellationToken cancellationToken, bool allowTruncation = false, bool strictUtf8 = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using Activity? activity = GitDiagnostics.Start(arguments[0]);
        var marker = Path.Combine(checkout, ".git");
        if (!Directory.Exists(marker) && !File.Exists(marker))
        {
            GitDiagnostics.RecordFailure(activity, GitFailureReason.NotRepository);
            throw failure(GitFailureReason.NotRepository);
        }

        ProcessStartInfo start = Prepare(checkout, arguments, overrides);
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("Git did not start.");
        }
        catch (Exception error) when (error is Win32Exception or IOException or InvalidOperationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GitDiagnostics.RecordFailure(activity, GitFailureReason.NotStarted, cause: error);
            throw failure(GitFailureReason.NotStarted);
        }

        using (process)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                process.StandardInput.Close();
                Task<string> error = ReadErrorAsync(process.StandardError, timeout.Token);
                Task<(string Output, bool Truncated)> output = ReadOutputAsync(process, limit, timeout.Token, strictUtf8);
                await Task.WhenAll(process.WaitForExitAsync(timeout.Token), output, error).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                (string text, bool truncated) = await output.ConfigureAwait(false);
                int exitCode = process.ExitCode;
                if (truncated)
                {
                    // The output reader stopped Git. Its exit code cannot explain why the caller could not use the output.
                    GitFailureReason truncation = allowTruncation ? GitFailureReason.None : GitFailureReason.OutputLimit;
                    if (!allowTruncation)
                    {
                        GitDiagnostics.RecordFailure(activity, truncation);
                    }

                    return new(exitCode, text, true, truncation);
                }

                string standardError = await error.ConfigureAwait(false);
                bool accepted = acceptedExitCodes?.Contains(exitCode) ?? exitCode == 0;
                GitFailureReason reason = accepted ? GitFailureReason.None : GitDiagnostics.Classify(standardError);
                if (arguments[0] == "remote" && accepted && string.IsNullOrWhiteSpace(text))
                {
                    reason = GitFailureReason.NoOrigin;
                }

                if (reason != GitFailureReason.None)
                {
                    GitDiagnostics.RecordFailure(activity, reason, exitCode, standardError);
                }

                return new(exitCode, text, truncated, reason);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                GitDiagnostics.RecordFailure(activity, GitFailureReason.Timeout);
                throw failure(GitFailureReason.Timeout);
            }
            catch (DecoderFallbackException)
            {
                throw new RepositoryChangesException("Git returned a filename Epic cannot represent. Preserve the local work and try again.");
            }
            catch (IOException error)
            {
                cancellationToken.ThrowIfCancellationRequested();
                GitDiagnostics.RecordFailure(activity, GitFailureReason.Other, cause: error);
                throw failure(GitFailureReason.Other);
            }
            finally
            {
                Stop(process);
            }
        }
    }

    private static RepositoryChangesException ChangesFailure(GitFailureReason reason) => new(reason switch
    {
        GitFailureReason.NotRepository => "The registered folder is not a Git checkout root.",
        GitFailureReason.Timeout => "Reading changes from Git timed out. Try refreshing the file list.",
        _ => "Could not run Git. Check that Git is installed and the checkout is accessible."
    });

    private static PullRequestAccessException OriginFailure(GitFailureReason reason) => new(reason switch
    {
        GitFailureReason.NoOrigin => "This checkout needs a Git origin remote to list pull requests.",
        GitFailureReason.NotRepository => "This folder is not a Git repository root.",
        GitFailureReason.Timeout => "Reading this checkout's Git origin timed out. Try again after checking Git.",
        _ => "Could not read this checkout's Git origin. Check that Git and the checkout folder are available."
    });

    private static async Task<(string Output, bool Truncated)> ReadOutputAsync(Process process, int limit, CancellationToken cancellationToken, bool strictUtf8)
    {
        (string output, bool truncated) = await ReadAsync(process.StandardOutput.BaseStream, limit, cancellationToken, strictUtf8).ConfigureAwait(false);
        if (truncated)
        {
            Stop(process);
        }

        return (output, truncated);
    }

    /// <summary>
    /// Keeps the diagnostic prefix while draining standard error so Git cannot block on its pipe.
    /// </summary>
    internal static async Task<string> ReadErrorAsync(StreamReader stream, CancellationToken cancellationToken)
    {
        var prefix = new char[GitDiagnostics.StandardErrorLimit];
        int length = await stream.ReadBlockAsync(prefix.AsMemory(), cancellationToken).ConfigureAwait(false);
        // ReadBlock may already have buffered extra bytes. Discard those and drain anything still in the pipe.
        await stream.BaseStream.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
        return new string(prefix, 0, length);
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
        start.Environment["GIT_NO_REPLACE_OBJECTS"] = "1";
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

    /// <summary>
    /// Stops Git and its child processes if they are still active.
    /// </summary>
    internal static void Stop(Process process)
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

    private static readonly UTF8Encoding s_strictUtf8 = new(false, true);

    private static async Task<(string Output, bool Truncated)> ReadAsync(Stream stream, int limit, CancellationToken cancellationToken, bool strictUtf8)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, cancellationToken);
            if (count == 0)
            {
                Encoding encoding = strictUtf8 ? s_strictUtf8 : Encoding.UTF8;
                return (encoding.GetString(output.GetBuffer(), 0, (int)output.Length), false);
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
internal sealed record GitDiffResult(int ExitCode, string Output, bool Truncated, GitFailureReason Reason);

/// <summary>
/// Pairs a registered checkout with the configuration that keeps its own filter drivers from running.
/// </summary>
/// <param name="Path">The checkout root.</param>
/// <param name="Overrides">Settings that take precedence over the checkout's configuration on every read.</param>
internal sealed record GitCheckout(string Path, IReadOnlyList<KeyValuePair<string, string>> Overrides);
