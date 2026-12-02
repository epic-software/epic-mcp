using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace Epic.Reviews;

/// <summary>
/// Holds the display choices an import stored next to a revision.
/// </summary>
/// <param name="PrimaryCodeExcerptId">The excerpt the import marked as primary, or null.</param>
/// <param name="HighlightedRanges">Highlighted line ranges per excerpt identity, or null.</param>
/// <param name="ClaimRationale">The rationale of the imported claim classification, or null.</param>
/// <param name="Likelihood">The imported likelihood text, or null.</param>
internal sealed record ImportedPresentation(string? PrimaryCodeExcerptId,
    Dictionary<string, Contracts.LineRange[]>? HighlightedRanges, string? ClaimRationale = null, string? Likelihood = null);

/// <summary>
/// Reads imported display choices from the block metadata and the report of a revision.
/// </summary>
/// <remarks>
/// Imported choices are optional decoration. Malformed metadata yields no presentation and never fails a read
/// or changes the authored evidence.
/// </remarks>
internal static class ImportedPresentationReader
{
    private const string BlockStart = "<!-- epic-text:";
    private const string BlockEnd = "<!-- /epic-text:";
    private const string BlockClose = " -->";

    /// <summary>
    /// Reads the presentation an import stored with a revision.
    /// </summary>
    /// <param name="blockMetadata">The opaque block metadata of the revision, or null.</param>
    /// <param name="report">Returns the report bytes; called only when a text block must be read.</param>
    /// <param name="claimAssessment">The authored claim assessment the imported rationale must still describe, or null.</param>
    /// <returns>The imported presentation, or null when there is none or the metadata is not valid JSON.</returns>
    internal static ImportedPresentation? Read(string? blockMetadata, Func<byte[]> report, string? claimAssessment)
    {
        if (blockMetadata is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(blockMetadata);
            JsonElement root = document.RootElement;
            ImportedPresentation? presentation = Property(root, "evidencePresentation")?.Deserialize<ImportedPresentation>(JsonSerializerOptions.Web);
            JsonElement? source = Property(root, "finding") ?? Property(root, "flag");
            if (source is not { } imported)
            {
                return presentation;
            }

            return (presentation ?? new(null, null)) with
            {
                ClaimRationale = Rationale(imported, claimAssessment),
                Likelihood = Likelihood(imported, report)
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Selects the imported highlights of one excerpt.
    /// </summary>
    /// <param name="presentation">The imported presentation, or null.</param>
    /// <param name="excerptId">The excerpt identity, or null for an excerpt without one.</param>
    /// <returns>The ranges with positive, ordered coordinates. Empty when there are none.</returns>
    internal static ImmutableArray<Contracts.LineRange> Highlights(ImportedPresentation? presentation, string? excerptId)
    {
        Contracts.LineRange[]? ranges = excerptId is null ? null : presentation?.HighlightedRanges?.GetValueOrDefault(excerptId);
        return ranges is null
            ? []
            : [.. ranges.Where(range => range is not null && range.StartLine > 0 && range.EndLine >= range.StartLine)];
    }

    private static JsonElement? Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property) && property.ValueKind != JsonValueKind.Null
            ? property
            : null;

    private static string? Text(JsonElement value, string name) =>
        Property(value, name) is { ValueKind: JsonValueKind.String } property ? property.GetString() : null;

    private static string? Rationale(JsonElement source, string? claimAssessment)
    {
        if (claimAssessment is null || Property(source, "claimAssessment") is not { } claim)
        {
            return null;
        }

        string? kind = Text(claim, "claimKind");
        string? relationship = Text(claim, "changeRelationship");
        string? rationale = Text(claim, "rationale");
        if (kind is null || relationship is null || rationale is null)
        {
            return null;
        }

        // An imported classification describes only the assessment it was saved with.
        string imported = $"{kind}\n{relationship}\n{rationale}".ReplaceLineEndings("\n");
        return claimAssessment.ReplaceLineEndings("\n") == imported ? rationale : null;
    }

    private static string? Likelihood(JsonElement source, Func<byte[]> report)
    {
        if (Property(source, "likelihood") is not { } likelihood)
        {
            return null;
        }

        if (likelihood.ValueKind == JsonValueKind.String)
        {
            return likelihood.GetString();
        }

        return Text(likelihood, "key") is { Length: > 0 } key ? TextBlock(report(), key) : null;
    }

    private static string? TextBlock(byte[] report, string key)
    {
        string start = BlockStart + key + BlockClose;
        string end = BlockEnd + key + BlockClose;
        using var reader = new StreamReader(new MemoryStream(report, writable: false));
        while (reader.ReadLine() is { } line)
        {
            if (line.Trim() != start)
            {
                continue;
            }

            var text = new StringBuilder();
            while (reader.ReadLine() is { } body)
            {
                string marker = body.Trim();
                if (marker == end)
                {
                    return text.ToString().Trim();
                }

                // A damaged block must not consume another piece of evidence.
                if (marker.StartsWith(BlockStart, StringComparison.Ordinal) || marker.StartsWith(BlockEnd, StringComparison.Ordinal))
                {
                    return null;
                }

                text.Append(body).Append('\n');
            }
        }

        return null;
    }
}
