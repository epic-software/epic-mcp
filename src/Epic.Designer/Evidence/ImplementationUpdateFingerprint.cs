using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Designer.Contracts;

namespace Epic.Designer;

/// <summary>
/// Computes the fingerprint that decides whether a repeated update ID carries the same request.
/// </summary>
/// <remarks>
/// The layout is frozen and written field by field, so renaming or reordering a member of the request
/// contract cannot change the fingerprint of a retained update. The preview ID is left out: it selects
/// how the evidence is captured, not what is recorded. A change to the layout makes every retained
/// update ID look like a different request; it needs a new version and a test vector, and the old
/// layout must stay available for retained rows.
/// </remarks>
internal static class ImplementationUpdateFingerprint
{
    /// <summary>
    /// Fingerprints an admitted request together with the actor it is recorded for.
    /// </summary>
    /// <param name="request">The request after admission: normalized IDs, ref, commit and wording versions.</param>
    /// <param name="actor">The nonblank attribution of the assessment.</param>
    /// <returns>The lowercase hexadecimal SHA-256 hash of layout version 1.</returns>
    /// <exception cref="ArgumentNullException">The request or the actor is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The assessment is not a defined value.</exception>
    internal static string Of(RecordImplementationUpdate request, string actor)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("Version", 1);
            writer.WriteString("WorkspaceId", request.WorkspaceId);
            writer.WriteString("StepId", request.StepId);
            writer.WriteString("RequirementId", request.RequirementId);
            writer.WriteString("GitRepositorySourceId", request.GitRepositorySourceId);
            writer.WriteString("RefName", request.RefName);
            writer.WriteString("ScannedHeadCommit", request.ScannedHeadCommit);
            writer.WriteString("ExpectedRequirementVersion", request.ExpectedRequirementVersion);
            writer.WriteString("ExpectedStepVersion", request.ExpectedStepVersion);
            // An absent value is written as null, so it cannot be confused with a missing member.
            writer.WriteString("ExpectedLatestUpdateId", request.ExpectedLatestUpdateId?.ToString("D"));
            writer.WriteString("UpdateId", request.UpdateId);
            writer.WriteString("Assessment", request.Assessment switch
            {
                ImplementationAssessment.Implemented => "Implemented",
                ImplementationAssessment.Partial => "Partial",
                ImplementationAssessment.NoImplementationFound => "NoImplementationFound",
                _ => throw new ArgumentOutOfRangeException(nameof(request), "The assessment is not a defined value.")
            });
            writer.WriteString("Summary", request.Summary);
            writer.WriteString("Gaps", request.Gaps);
            writer.WriteStartArray("Locations");
            foreach (CodeLocationInput location in request.Locations ?? [])
            {
                writer.WriteStartObject();
                writer.WriteString("RelativePath", location.RelativePath);
                writer.WriteString("ArchiveEntryPath", location.ArchiveEntryPath);
                writer.WriteNumber("StartLine", location.StartLine);
                writer.WriteNumber("EndLine", location.EndLine);
                writer.WriteString("Explanation", location.Explanation);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteString("Actor", actor);
            writer.WriteEndObject();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }
}
