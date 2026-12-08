using Epic.Primitives;
using Epic.Reviews.Domain.Code;

namespace Epic.Reviews.Domain.Base;

/// <summary>
/// Groups authored evidence without lifecycle, decision or publication state.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record ConcernContent
{
    /// <summary>
    /// Nonblank exact authored title.
    /// </summary>
    public string Title { get; }
    /// <summary>
    /// Nonblank exact authored concern description.
    /// </summary>
    public string ShortDescription { get; }
    /// <summary>
    /// Severity selected from the review scale.
    /// </summary>
    public Severity Severity { get; }
    /// <summary>
    /// Optional supplied authorship, never inferred from workflow actors.
    /// </summary>
    public Reporter? Reporter { get; }
    /// <summary>
    /// Optional source evidence; null and empty remain distinct.
    /// </summary>
    public EvidenceList<CodeExcerpt>? CodeExcerpts { get; }
    /// <summary>
    /// Optional authored claim assessment.
    /// </summary>
    public ClaimAssessment? ClaimAssessment { get; }
    /// <summary>
    /// Optional ordered causal steps.
    /// </summary>
    public ChainOfEvents? ChainOfEvents { get; }
    /// <summary>
    /// Optional plan and retained evidence.
    /// </summary>
    public ReproductionReport? ReproductionReport { get; }
    /// <summary>
    /// Optional documentary evidence; null and empty remain distinct.
    /// </summary>
    public EvidenceList<Citation>? Citations { get; }

    /// <summary>
    /// Captures authored evidence and requires causal step references to resolve within this content.
    /// </summary>
    /// <param name="title">Nonblank exact authored title.</param>
    /// <param name="shortDescription">Nonblank exact authored concern description.</param>
    /// <param name="severity">Severity selected from the review scale.</param>
    /// <param name="reporter">Optional supplied authorship, never inferred from workflow actors.</param>
    /// <param name="codeExcerpts">Optional source evidence; null and empty remain distinct.</param>
    /// <param name="claimAssessment">Optional authored claim assessment.</param>
    /// <param name="chainOfEvents">Optional ordered causal steps.</param>
    /// <param name="reproductionReport">Optional plan and retained evidence.</param>
    /// <param name="citations">Optional documentary evidence; null and empty remain distinct.</param>
    /// <exception cref="ArgumentNullException">The title, description or severity is null.</exception>
    /// <exception cref="InputRuleException">A required string is blank, excerpt IDs repeat, or a causal step cites an absent excerpt.</exception>
    public ConcernContent(string title, string shortDescription, Severity severity, Reporter? reporter = null, EvidenceList<CodeExcerpt>? codeExcerpts = null, ClaimAssessment? claimAssessment = null, ChainOfEvents? chainOfEvents = null, ReproductionReport? reproductionReport = null, EvidenceList<Citation>? citations = null)
    {
        var excerptIds = new HashSet<string>(StringComparer.Ordinal);
        if (codeExcerpts is not null)
        {
            foreach (CodeExcerpt excerpt in codeExcerpts)
            {
                if (excerpt.Id is { } id && !excerptIds.Add(id))
                {
                    throw new InputRuleException("Excerpt IDs must be unique within a revision.", nameof(codeExcerpts));
                }
            }
        }

        if (chainOfEvents?.Steps.Any(step => step.CodeExcerptId is { } id && !excerptIds.Contains(id)) == true)
        {
            throw new InputRuleException("Every cited excerpt must exist in the same revision.", nameof(chainOfEvents));
        }

        Title = DomainGuard.Text(title, nameof(title));
        ShortDescription = DomainGuard.Text(shortDescription, nameof(shortDescription));
        Severity = severity ?? throw new ArgumentNullException(nameof(severity));
        Reporter = reporter;
        CodeExcerpts = codeExcerpts;
        ClaimAssessment = claimAssessment;
        ChainOfEvents = chainOfEvents;
        ReproductionReport = reproductionReport;
        Citations = citations;

    }
}
