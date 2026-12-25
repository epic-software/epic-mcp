using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Decides which registered sources a read may show, and with which labels.
/// </summary>
/// <remarks>
/// A PC asks the provider on every read, with <see cref="HostedSourceAccess"/>. A host without provider access shows
/// what was recorded, with <see cref="RecordedSources"/>. The composition chooses; the reads do not know which it is.
/// </remarks>
public interface ISourceVisibility
{
    /// <summary>
    /// Answers the sources that may be shown.
    /// </summary>
    /// <param name="sources">The sources that the read found.</param>
    /// <param name="cancellationToken">Ends the check.</param>
    /// <returns>The visible sources, and whether one of them could not be checked.</returns>
    Task<VisibleSources> VisibleAsync(IEnumerable<GitRepositorySource> sources, CancellationToken cancellationToken);
}

/// <summary>
/// Returns readable sources and whether a provider could not be checked.
/// </summary>
/// <param name="Sources">The sources that may be shown, by ID, with the labels to show.</param>
/// <param name="EvidenceUnavailable">True when a source could not be checked and is therefore left out.</param>
public sealed record VisibleSources(IReadOnlyDictionary<Guid, GitRepositorySource> Sources, bool EvidenceUnavailable);
