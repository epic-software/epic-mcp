using System.Buffers;
using System.Text.Json;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Verification;

namespace Epic.Reviews.Domain.Base;

/// <summary>
/// Writes canonical envelope version 1 field by field so the revision digest never depends on serializer reflection.
/// </summary>
/// <remarks>
/// The byte layout is frozen: property names, property order, null handling, enum encoding and the default JSON text
/// encoder reproduce the envelope that earlier builds produced through System.Text.Json reflection, so digests stored
/// before this writer existed stay valid. Renaming or reordering a domain property no longer changes any digest.
/// That covers the digest only. The stored evidence documents have their own frozen names, which the SQL
/// adapter owns; a domain rename must be reflected there, where it is a compile error until it is.
/// Changing anything in this file changes every stored digest; do that only together with a new envelope version,
/// a migration of retained revisions and an update of the full-graph vector in the domain tests.
/// </remarks>
internal static class CanonicalEnvelope
{
    /// <summary>
    /// Identifies the frozen layout written by this class.
    /// </summary>
    internal const int Version = 1;

    /// <summary>
    /// Produces the exact UTF-8 envelope bytes that participate in a revision digest.
    /// </summary>
    /// <param name="schemaVersion">Caller evidence schema version, already validated as positive.</param>
    /// <param name="repositoryKey">Repository scope of the revision.</param>
    /// <param name="content">Immutable authored content.</param>
    /// <param name="blockMetadata">Opaque block metadata; null and empty remain distinct.</param>
    /// <returns>Compact JSON without indentation, escaped with the default JSON text encoder.</returns>
    internal static byte[] Write(int schemaVersion, RepositoryKey repositoryKey, ConcernContent content, string? blockMetadata)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("EnvelopeVersion", Version);
            writer.WriteNumber("SchemaVersion", schemaVersion);
            writer.WriteString("RepositoryKey", repositoryKey.Value);
            writer.WritePropertyName("Content");
            WriteContent(writer, content);
            WriteNullableString(writer, "BlockMetadata", blockMetadata);
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static void WriteContent(Utf8JsonWriter writer, ConcernContent content)
    {
        writer.WriteStartObject();
        writer.WriteString("Title", content.Title);
        writer.WriteString("ShortDescription", content.ShortDescription);
        writer.WritePropertyName("Severity");
        WriteValueObject(writer, content.Severity.Value);

        writer.WritePropertyName("Reporter");
        if (content.Reporter is { } reporter)
        {
            writer.WriteStartObject();
            writer.WriteString("DisplayName", reporter.DisplayName);
            WriteNullableString(writer, "Initials", reporter.Initials);
            WriteNullableString(writer, "ExternalSubject", reporter.ExternalSubject);
            writer.WriteEndObject();
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WritePropertyName("CodeExcerpts");
        WriteList(writer, content.CodeExcerpts, WriteCodeExcerpt);

        writer.WritePropertyName("ClaimAssessment");
        if (content.ClaimAssessment is { } claim)
        {
            writer.WriteStartObject();
            writer.WriteString("Text", claim.Text);
            writer.WriteEndObject();
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WritePropertyName("ChainOfEvents");
        if (content.ChainOfEvents is { } chain)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("Steps");
            WriteList(writer, chain.Steps, WriteStep);
            writer.WriteEndObject();
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WritePropertyName("ReproductionReport");
        if (content.ReproductionReport is { } reproduction)
        {
            writer.WriteStartObject();
            writer.WriteString("Plan", reproduction.Plan);
            writer.WritePropertyName("ExecutionRuns");
            WriteList(writer, reproduction.ExecutionRuns, WriteExecutionRun);
            writer.WritePropertyName("Verification");
            WriteList(writer, reproduction.Verification, WriteObservation);
            writer.WriteEndObject();
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WritePropertyName("Citations");
        WriteList(writer, content.Citations, WriteCitation);
        writer.WriteEndObject();
    }

    private static void WriteCodeExcerpt(Utf8JsonWriter writer, CodeExcerpt excerpt)
    {
        writer.WriteStartObject();
        writer.WritePropertyName("CodeReference");
        WriteCodeReference(writer, excerpt.CodeReference);
        writer.WriteString("Text", excerpt.Text);
        // The excerpt identity is the one optional member omitted when absent; null is not written.
        if (excerpt.Id is { } id)
        {
            writer.WriteString("Id", id);
        }

        writer.WriteEndObject();
    }

    private static void WriteCodeReference(Utf8JsonWriter writer, CodeReference reference)
    {
        writer.WriteStartObject();
        writer.WritePropertyName("RepositoryKey");
        WriteValueObject(writer, reference.RepositoryKey.Value);
        writer.WriteString("Commit", reference.Commit);
        writer.WriteString("Path", reference.Path);
        writer.WritePropertyName("Lines");
        if (reference.Lines is { } lines)
        {
            WriteValueObject(writer, lines.Value);
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WriteEndObject();
    }

    private static void WriteStep(Utf8JsonWriter writer, ChainOfEventsStep step)
    {
        writer.WriteStartObject();
        writer.WriteString("Description", step.Description);
        WriteNullableString(writer, "CodeExcerptId", step.CodeExcerptId);
        writer.WriteEndObject();
    }

    private static void WriteExecutionRun(Utf8JsonWriter writer, ExecutionRun run)
    {
        writer.WriteStartObject();
        writer.WriteNumber("Outcome", (int)run.Outcome);
        WriteNullableString(writer, "SuppliedBy", run.SuppliedBy);
        WriteNullableString(writer, "Output", run.Output);
        writer.WriteEndObject();
    }

    private static void WriteObservation(Utf8JsonWriter writer, VerificationObservation observation)
    {
        writer.WriteStartObject();
        writer.WritePropertyName("Id");
        WriteValueObject(writer, observation.Id.Value);
        writer.WritePropertyName("ConcernContentRevisionId");
        writer.WriteStartObject();
        writer.WritePropertyName("Scope");
        writer.WriteStartObject();
        writer.WritePropertyName("RepositoryKey");
        WriteValueObject(writer, observation.ConcernContentRevisionId.Scope.RepositoryKey.Value);
        writer.WriteEndObject();
        writer.WritePropertyName("RevisionId");
        WriteValueObject(writer, observation.ConcernContentRevisionId.RevisionId.Value);
        writer.WriteEndObject();
        writer.WritePropertyName("SourcePin");
        writer.WriteStartObject();
        writer.WritePropertyName("RepositoryKey");
        WriteValueObject(writer, observation.SourcePin.RepositoryKey.Value);
        writer.WriteString("Commit", observation.SourcePin.Commit);
        writer.WritePropertyName("CodeReference");
        if (observation.SourcePin.CodeReference is { } placement)
        {
            WriteCodeReference(writer, placement);
        }
        else
        {
            writer.WriteNullValue();
        }

        writer.WriteEndObject();
        writer.WritePropertyName("Outcome");
        WriteValueObject(writer, observation.Outcome.Value);
        WriteNullableTimestamp(writer, "RecordedAt", observation.RecordedAt);
        WriteNullableTimestamp(writer, "ReproductionDate", observation.ReproductionDate);
        WriteNullableString(writer, "SuppliedAuthority", observation.SuppliedAuthority);
        WriteNullableString(writer, "Preconditions", observation.Preconditions);
        WriteNullableString(writer, "Scope", observation.Scope);
        writer.WriteEndObject();
    }

    private static void WriteCitation(Utf8JsonWriter writer, Citation citation)
    {
        writer.WriteStartObject();
        writer.WriteString("Reference", citation.Reference);
        WriteNullableString(writer, "Description", citation.Description);
        writer.WritePropertyName("Captures");
        WriteList(writer, citation.Captures, WriteCapture);
        writer.WriteEndObject();
    }

    private static void WriteCapture(Utf8JsonWriter writer, DocumentCapture capture)
    {
        writer.WriteStartObject();
        writer.WriteString("Passage", capture.Passage);
        WriteNullableString(writer, "SuppliedBy", capture.SuppliedBy);
        writer.WriteEndObject();
    }

    // Single-member value objects (RepositoryKey, RevisionId, LineRange, Severity, ...) all serialize as {"Value":"..."}.
    private static void WriteValueObject(Utf8JsonWriter writer, string value)
    {
        writer.WriteStartObject();
        writer.WriteString("Value", value);
        writer.WriteEndObject();
    }

    private static void WriteList<T>(Utf8JsonWriter writer, EvidenceList<T>? items, Action<Utf8JsonWriter, T> writeItem) where T : notnull
    {
        if (items is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (T item in items)
        {
            writeItem(writer, item);
        }

        writer.WriteEndArray();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteNullableTimestamp(Utf8JsonWriter writer, string name, DateTimeOffset? value)
    {
        if (value is { } timestamp)
        {
            writer.WriteString(name, timestamp);
        }
        else
        {
            writer.WriteNull(name);
        }
    }
}
