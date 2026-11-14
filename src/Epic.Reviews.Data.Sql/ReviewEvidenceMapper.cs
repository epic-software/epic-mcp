using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Contracts = Epic.Reviews.Contracts;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Maps validated evidence once for both Findings and Flags.
/// </summary>
internal static class ReviewEvidenceMapper
{
    /// <summary>
    /// Preserves authored facts before optional imported display choices are applied.
    /// </summary>
    /// <param name="revision">The already validated immutable evidence revision.</param>
    /// <returns>A transport snapshot preserving null inventories, capture order and supplied attribution.</returns>
    /// <remarks>
    /// StartLine is inferred only from a positive integer or an ordered integer range. Other authored
    /// line formats remain intact with unknown numbering. Invalid imported highlight coordinates are
    /// omitted. Malformed presentation JSON is ignored; canonical evidence is unchanged.
    /// Report bytes are copied only when a presentation block must be read from the report.
    /// </remarks>
    internal static Contracts.EvidenceRevision Map(ConcernContentRevision revision)
    {
        ConcernContent content = revision.Content;
        ImportedPresentation? imported = ReadPresentation(revision.BlockMetadata, revision.GetReportBytes, content.ClaimAssessment?.Text);
        var evidence = new Contracts.ReviewEvidence(
            content.Reporter is { } reporter ? new(reporter.DisplayName, reporter.Initials, reporter.ExternalSubject) : null,
            content.ClaimAssessment?.Text,
            content.CodeExcerpts?.Select(excerpt => new Contracts.CodeExcerpt(excerpt.Id, excerpt.CodeReference.RepositoryKey.Value,
                excerpt.CodeReference.Path, excerpt.CodeReference.Lines?.Value, StartLine(excerpt.CodeReference.Lines?.Value),
                excerpt.Text, excerpt.CodeReference.Commit, Ranges(imported, excerpt.Id))).ToImmutableArray(),
            content.ChainOfEvents?.Steps.Select(step => new Contracts.ChainStep(step.Description, step.CodeExcerptId)).ToImmutableArray(),
            Reproduction(content.ReproductionReport),
            content.Citations?.Select(citation => new Contracts.Citation(citation.Reference, citation.Description,
                citation.Captures?.Select(capture => new Contracts.Capture(capture.Passage, capture.SuppliedBy)).ToImmutableArray())).ToImmutableArray());
        return new(revision.Reference.RevisionId.Value, revision.Reference.Scope.RepositoryKey.Value, content.Title,
            content.ShortDescription, ReviewMapping.Severity(content.Severity.DisplayValue), evidence,
            new(imported?.PrimaryCodeExcerptId, imported?.ClaimRationale, imported?.Likelihood));
    }

    private static ImmutableArray<Contracts.LineRange> Ranges(ImportedPresentation? presentation, string? id) =>
        (id is null ? null : presentation?.HighlightedRanges?.GetValueOrDefault(id))?
            .Where(range => range is not null && range.StartLine > 0 && range.EndLine >= range.StartLine).ToImmutableArray() ?? [];

    private static int? StartLine(string? source)
    {
        if (source is null)
        {
            return null;
        }

        Match match = Regex.Match(source, @"^(?<start>[1-9][0-9]*)(?:-(?<end>[1-9][0-9]*))?$", RegexOptions.CultureInvariant);
        if (!match.Success || !int.TryParse(match.Groups["start"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var start))
        {
            return null;
        }

        return !match.Groups["end"].Success || (int.TryParse(match.Groups["end"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var end) && end >= start)
            ? start : null;
    }

    private static Contracts.ReproductionEvidence? Reproduction(ReproductionReport? report) => report is null ? null : new(report.Plan,
        report.ExecutionRuns?.Select(run => new Contracts.ExecutionEvidence(run.Outcome switch
        {
            ExecutionOutcome.Reproduced => Contracts.ExecutionStatus.Reproduced,
            ExecutionOutcome.NotReproduced => Contracts.ExecutionStatus.NotReproduced,
            ExecutionOutcome.Inconclusive => Contracts.ExecutionStatus.Inconclusive,
            ExecutionOutcome.Blocked => Contracts.ExecutionStatus.Blocked,
            ExecutionOutcome.NotRun => Contracts.ExecutionStatus.NotRun,
            _ => throw new InvalidDataException("Stored execution outcome is invalid.")
        }, run.SuppliedBy, run.Output)).ToImmutableArray(),
        report.Verification?.Select(observation => new Contracts.VerificationEvidence(
            Id: observation.Id.Value,
            RevisionRepositoryKey: observation.ConcernContentRevisionId.Scope.RepositoryKey.Value,
            RevisionId: observation.ConcernContentRevisionId.RevisionId.Value,
            SourceRepositoryKey: observation.SourcePin.RepositoryKey.Value,
            SourceCommit: observation.SourcePin.Commit,
            Outcome: observation.Outcome.Value,
            Location: observation.SourcePin.CodeReference is { } location ? new(location.RepositoryKey.Value, location.Commit, location.Path, location.Lines?.Value) : null,
            RecordedAt: observation.RecordedAt,
            ReproductionDate: observation.ReproductionDate,
            SuppliedAuthority: observation.SuppliedAuthority,
            Preconditions: observation.Preconditions,
            Scope: observation.Scope)).ToImmutableArray());

    private static ImportedPresentation? ReadPresentation(string? metadata, Func<byte[]> report, string? assessment)
    {
        if (metadata is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(metadata);
            JsonElement root = document.RootElement;
            ImportedPresentation? presentation = ReadProperty(root, "evidencePresentation")?.Deserialize<ImportedPresentation>(JsonSerializerOptions.Web);
            JsonElement? source = ReadProperty(root, "finding") ?? ReadProperty(root, "flag");
            if (source is null)
            {
                return presentation;
            }

            return (presentation ?? new(null, null)) with
            {
                ClaimRationale = ReadRationale(source.Value, assessment),
                Likelihood = ReadLikelihood(source.Value, report)
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? ReadProperty(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property)
            && property.ValueKind != JsonValueKind.Null ? property : null;

    private static string? ReadString(JsonElement value, string name) =>
        ReadProperty(value, name) is { ValueKind: JsonValueKind.String } property ? property.GetString() : null;

    private static string? ReadRationale(JsonElement source, string? assessment)
    {
        if (assessment is null || ReadProperty(source, "claimAssessment") is not { } claim)
        {
            return null;
        }

        var kind = ReadString(claim, "claimKind");
        var relationship = ReadString(claim, "changeRelationship");
        var rationale = ReadString(claim, "rationale");
        // An imported classification describes only the assessment it was saved with.
        return kind is not null && relationship is not null && rationale is not null
            && assessment.ReplaceLineEndings("\n") == $"{kind}\n{relationship}\n{rationale}".ReplaceLineEndings("\n")
            ? rationale : null;
    }

    private static string? ReadLikelihood(JsonElement source, Func<byte[]> report)
    {
        if (ReadProperty(source, "likelihood") is not { } likelihood)
        {
            return null;
        }

        if (likelihood.ValueKind == JsonValueKind.String)
        {
            return likelihood.GetString();
        }

        if (ReadString(likelihood, "key") is not { Length: > 0 } key)
        {
            return null;
        }

        var start = $"<!-- epic-text:{key} -->";
        var end = $"<!-- /epic-text:{key} -->";
        using var reader = new StreamReader(new MemoryStream(report(), writable: false));
        while (reader.ReadLine() is { } line)
        {
            if (line.Trim() != start)
            {
                continue;
            }

            var text = new StringBuilder();
            while (reader.ReadLine() is { } body)
            {
                var marker = body.Trim();
                if (marker == end)
                {
                    return text.ToString().Trim();
                }
                // A damaged block must not consume another piece of evidence.
                if (marker.StartsWith("<!-- epic-text:", StringComparison.Ordinal)
                    || marker.StartsWith("<!-- /epic-text:", StringComparison.Ordinal))
                {
                    return null;
                }

                text.Append(body).Append('\n');
            }
        }

        return null;
    }

    private sealed record ImportedPresentation(string? PrimaryCodeExcerptId,
        Dictionary<string, Contracts.LineRange[]>? HighlightedRanges, string? ClaimRationale = null, string? Likelihood = null);

}
