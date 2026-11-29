using System.ComponentModel;
using System.Diagnostics;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace;

namespace Epic.Infra.Git;

/// <summary>
/// Reads only the registered checkout's origin and keeps Git off the host's stdio transport.
/// </summary>
public sealed class GitOriginQueryService : IGitOriginQueryService, IWorkspaceCheckoutOriginReader
{
    async Task<string?> IWorkspaceCheckoutOriginReader.ReadAsync(string checkoutPath, CancellationToken cancellationToken)
    {
        try
        {
            return await GetOriginAsync(checkoutPath, cancellationToken).ConfigureAwait(false);
        }
        catch (PullRequestAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<string> GetOriginAsync(string? path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new PullRequestAccessException("This repository has no registered checkout.");
        }
        // Git otherwise searches parent folders and can resolve another repository's origin.
        var marker = Path.Combine(path, ".git");
        if (!Directory.Exists(marker) && !File.Exists(marker))
        {
            throw new PullRequestAccessException("This folder is not a Git repository root.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        // The same hardened start as checkout reads, so an inherited GIT_DIR or injected configuration cannot redirect this query.
        ProcessStartInfo start = GitDiffCommand.Prepare(path, ["remote", "get-url", "origin"]);
        try
        {
            using Process process = Process.Start(start)!;
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(output, error);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                if (!cancellationToken.IsCancellationRequested)
                {
                    throw new PullRequestAccessException("Reading this checkout's Git origin timed out. Try again after checking Git.");
                }

                throw;
            }
            var remote = (await output).Trim();
            if (process.ExitCode != 0 || remote.Length == 0)
            {
                throw new PullRequestAccessException("This checkout needs a Git origin remote to list pull requests.");
            }

            return remote;
        }
        catch (Exception error) when (error is Win32Exception or DirectoryNotFoundException or InvalidOperationException)
        {
            throw new PullRequestAccessException("Could not read this checkout's Git origin. Check that Git and the checkout folder are available.");
        }
    }
}
