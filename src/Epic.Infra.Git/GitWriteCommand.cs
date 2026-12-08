using System.ComponentModel;
using System.Diagnostics;
using Epic.Workspace.Contracts;

namespace Epic.Infra.Git;

/// <summary>
/// Runs checkout writes with isolated arguments, bounded process lifetime and user-safe failures.
/// </summary>
internal static class GitWriteCommand
{
    /// <summary>
    /// Runs one write and returns false only when Git requests confirmation before discarding worktree changes.
    /// </summary>
    internal static async Task<bool> RunAsync(string directory, IReadOnlyList<KeyValuePair<string, string>> overrides,
        string[] command, TimeSpan deadline, bool localTransport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using Activity? activity = GitDiagnostics.Start(command[0]);
        using var hooks = TempDirectory.CreateTempSubdirectory("epic-no-hooks-");
        string[] arguments =
        [
            "-c", $"core.hooksPath={hooks.Path}", "-c", "core.longpaths=true", "-c", "core.askPass=",
            "-c", "gc.auto=0", "-c", "maintenance.auto=false", "-c", "submodule.recurse=false",
            "-c", "protocol.allow=never", "-c", "protocol.https.allow=always",
            "-c", $"protocol.file.allow={(localTransport ? "always" : "never")}", .. command
        ];
        ProcessStartInfo start = GitDiffCommand.Prepare(directory, arguments, overrides);
        start.Environment.Remove("GIT_ALLOW_PROTOCOL");
        start.Environment.Remove("GIT_ASKPASS");
        start.Environment.Remove("SSH_ASKPASS");
        start.Environment["GIT_PROTOCOL_FROM_USER"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "never";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(deadline);
        try
        {
            using var process = new Process { StartInfo = start };
            if (!process.Start())
            {
                throw new WorkspaceWorktreeException("Git could not start.");
            }

            try
            {
                process.StandardInput.Close();
                Task<string> stderr = GitDiffCommand.ReadErrorAsync(process.StandardError, timeout.Token);
                Task stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                try
                {
                    await Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdout, stderr).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (process.HasExited && process.ExitCode == 0)
                {
                    return true;
                }
                if (process.ExitCode == 0)
                {
                    return true;
                }

                cancellationToken.ThrowIfCancellationRequested();

                GitFailureReason reason = GitDiagnostics.ClassifyWrite(await stderr.ConfigureAwait(false));
                GitDiagnostics.RecordFailure(activity, reason, process.ExitCode);
                if (reason == GitFailureReason.UncommittedChanges && command is ["worktree", "remove", ..])
                {
                    return false;
                }

                throw new WorkspaceWorktreeException(Message(reason));
            }
            finally
            {
                GitDiffCommand.Stop(process);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException expired) when (!cancellationToken.IsCancellationRequested)
        {
            GitDiagnostics.RecordFailure(activity, GitFailureReason.Timeout);
            throw new WorkspaceWorktreeException("Git timed out before confirming the checkout change. Refresh the checkout before retrying.",
                expired, outcomeUnknown: true);
        }
        catch (Exception error) when (error is IOException or Win32Exception or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GitDiagnostics.RecordFailure(activity, GitFailureReason.NotStarted);
            throw new WorkspaceWorktreeException("The Git operation could not complete. Check that Git and the workspace folder are accessible.", error);
        }
    }

    private static string Message(GitFailureReason reason) => reason switch
    {
        GitFailureReason.SignInRequired => "Git sign-in is required. Sign in to Git on this machine and try again.",
        GitFailureReason.RemoteNotFound => "Git could not find or access the remote repository.",
        GitFailureReason.BranchInUse => "That branch is already checked out in another worktree.",
        GitFailureReason.TargetExists => "The destination already exists. Refresh the repository list.",
        GitFailureReason.UnknownRevision => "Git could not find the requested branch or revision.",
        _ => "Git refused the checkout operation. Check the repository and try again."
    };

    private sealed class TempDirectory : IDisposable
    {
        private TempDirectory(string path) => Path = path;
        public string Path { get; }
        public static TempDirectory CreateTempSubdirectory(string prefix) => new(Directory.CreateTempSubdirectory(prefix).FullName);
        public void Dispose()
        {
            try
            {
                Directory.Delete(Path);
            }
            catch (DirectoryNotFoundException)
            {
                // A missing hooks directory already satisfies cleanup.
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Activity.Current?.AddEvent(new ActivityEvent("git.hooks_cleanup_failed"));
            }
        }
    }
}
