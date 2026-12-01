using System.Text;
using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Captures the code evidence Designer records, through the hosted repositories of a workspace.
/// </summary>
/// <remarks>
/// Workspace owns the provider connections and the reads. This class adds what belongs to evidence: which
/// files an inspection needs, the limits of one inspection, the text of a file or of an entry in a ZIP
/// package, and the exact excerpt of a line range. A failed provider read reaches the caller as the
/// Designer failure of the same kind. Instances hold no state and are safe from any thread.
/// </remarks>
/// <param name="repositories">The hosted repository reads of the workspace's provider connections.</param>
public sealed class HostedGitSource(IWorkspaceHostedRepositories repositories) : IHostedGitSourceReader
{
    /// <summary>
    /// The largest text file, or entry of a package, that an inspection reads.
    /// </summary>
    internal const int FileLimit = 4 * 1024 * 1024;

    // A package is read whole before one entry is taken from it, so it may be larger than a text file.
    private const int PackageLimit = 8 * 1024 * 1024;
    private const int ExcerptLimit = 1024 * 1024;
    private static readonly TimeSpan s_inspectionBudget = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public Uri NormalizeServiceUrl(string provider, Uri serviceUrl)
    {
        try
        {
            return repositories.NormalizeServiceUrl(provider, serviceUrl);
        }
        catch (WorkspaceProviderException error)
        {
            throw ProviderFailures.ToDesigner(error);
        }
    }

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator,
        CancellationToken cancellationToken) =>
        ReadAsync(() => repositories.ResolveAsync(connection, locator, cancellationToken));

    /// <inheritdoc />
    public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, GitRepositorySource source,
        CancellationToken cancellationToken) =>
        ReadAsync(() => repositories.ResolveByIdAsync(connection, source.NativeRepositoryId, cancellationToken));

    /// <inheritdoc />
    public Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
        CancellationToken cancellationToken) =>
        ReadAsync(() => repositories.ReadHeadAsync(connection, repository, refName, cancellationToken));

    /// <inheritdoc />
    public async Task<CodeLocation[]> ReadLocationsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
        GitSourceBaseline baseline, CodeLocationInput[] locations, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(s_inspectionBudget);
        var captured = new CodeLocation[locations.Length];
        int excerptBytes = 0;
        try
        {
            // Each file is read once, however many ranges and package entries are selected in it.
            IGrouping<string, (CodeLocationInput Selection, int Index)>[] selected = locations
                .Select((selection, index) => (Selection: selection, Index: index))
                .GroupBy(item => item.Selection.RelativePath, StringComparer.Ordinal).ToArray();
            HostedFile[] files = await ReadAsync(() => repositories.ReadFilesAsync(connection, repository, baseline.ScannedHeadCommit,
                selected.Select(file => new HostedFileRequest(file.Key,
                    file.Any(item => item.Selection.ArchiveEntryPath is not null) ? PackageLimit : FileLimit)).ToArray(),
                deadline.Token)).ConfigureAwait(false);
            for (int file = 0; file < selected.Length; file++)
            {
                using var source = new GitEvidenceText(files[file].Content);
                foreach (IGrouping<string?, (CodeLocationInput Selection, int Index)> entry in selected[file]
                    .GroupBy(item => item.Selection.ArchiveEntryPath, StringComparer.Ordinal))
                {
                    string sourceText = await source.ReadAsync(entry.Key, deadline.Token).ConfigureAwait(false);
                    foreach ((CodeLocationInput selection, int index) in entry)
                    {
                        deadline.Token.ThrowIfCancellationRequested();
                        string excerpt = ReadExcerpt(sourceText, selection.StartLine, selection.EndLine);
                        excerptBytes += Encoding.UTF8.GetByteCount(excerpt);
                        if (excerptBytes > ExcerptLimit)
                        {
                            throw new DesignerValidationException("The selected excerpts exceed the inspection size limit.");
                        }

                        captured[index] = new(baseline.GitRepositorySourceId, selection.RelativePath, selection.StartLine, selection.EndLine,
                            excerpt, files[file].LastChangedCommit, selection.Explanation, selection.ArchiveEntryPath);
                    }
                }
            }

            deadline.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DesignerSourceException("The Git inspection timed out.", error);
        }

        return captured;
    }

    private static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (WorkspaceProviderException error)
        {
            throw ProviderFailures.ToDesigner(error);
        }
    }

    // Returns the lines start to end with their own terminators. CR, LF and CRLF each end one line.
    private static string ReadExcerpt(string text, int start, int end)
    {
        int line = 1;
        int position = 0;
        int first = 0;
        while (position < text.Length)
        {
            if (line == start)
            {
                first = position;
            }

            int delimiter = text.AsSpan(position).IndexOfAny('\r', '\n');
            int next = delimiter < 0 ? text.Length : position + delimiter + 1;
            if (delimiter >= 0 && text[next - 1] == '\r' && next < text.Length && text[next] == '\n')
            {
                next++;
            }

            if (line == end)
            {
                return text[first..next];
            }

            position = next;
            line++;
        }

        throw new DesignerValidationException("The selected range is outside the file at the inspected commit.");
    }
}

/// <summary>
/// Reports a failed read of a workspace provider as the Designer failure of the same kind.
/// </summary>
internal static class ProviderFailures
{
    /// <summary>
    /// Maps an invalid request to a validation failure, hidden or missing content to not found, and a
    /// provider that could not answer to an unavailable source. The message is kept.
    /// </summary>
    internal static Exception ToDesigner(WorkspaceProviderException error) => error.Failure switch
    {
        WorkspaceProviderFailure.InvalidRequest => new DesignerValidationException(error.Message),
        WorkspaceProviderFailure.NotFound => new DesignerNotFoundException(error.Message),
        _ => new DesignerSourceException(error.Message, error)
    };
}
