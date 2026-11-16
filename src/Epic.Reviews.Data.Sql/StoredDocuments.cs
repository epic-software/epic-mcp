using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Domain.Verification;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Reads and writes the JSON documents that review rows store, with every stored name written down here.
/// </summary>
/// <remarks>
/// The stored names are frozen. They are listed next to the member that holds each value, so renaming a domain
/// or contract member is a compile error in this file until the pair is updated, and the stored name stays the
/// same. A member without an entry fails the first read or write instead of silently changing what is stored.
/// Changing a stored name, an order or an encoding needs a migration of the retained rows and an update of the
/// stored-format test vectors.
/// </remarks>
internal static class StoredDocuments
{
    /// <summary>
    /// The path of the reporter display name inside a stored content document, for SQL that reads it in place.
    /// </summary>
    internal const string ReporterDisplayNamePath = "$.Reporter.DisplayName";

    /// <summary>
    /// The path of the reporter initials inside a stored content document.
    /// </summary>
    internal const string ReporterInitialsPath = "$.Reporter.Initials";

    /// <summary>
    /// The path of the reporter subject inside a stored content document.
    /// </summary>
    internal const string ReporterSubjectPath = "$.Reporter.ExternalSubject";

    private const string ValueName = "Value";

    private static readonly Dictionary<Type, StoredMember[]> s_members = new()
    {
        [typeof(ConcernContent)] =
        [
            new("Title", nameof(ConcernContent.Title)),
            new("ShortDescription", nameof(ConcernContent.ShortDescription)),
            new("Severity", nameof(ConcernContent.Severity)),
            new("Reporter", nameof(ConcernContent.Reporter)),
            new("CodeExcerpts", nameof(ConcernContent.CodeExcerpts)),
            new("ClaimAssessment", nameof(ConcernContent.ClaimAssessment)),
            new("ChainOfEvents", nameof(ConcernContent.ChainOfEvents)),
            new("ReproductionReport", nameof(ConcernContent.ReproductionReport)),
            new("Citations", nameof(ConcernContent.Citations))
        ],
        [typeof(Reporter)] =
        [
            new("DisplayName", nameof(Reporter.DisplayName)),
            new("Initials", nameof(Reporter.Initials)),
            new("ExternalSubject", nameof(Reporter.ExternalSubject))
        ],
        [typeof(CodeExcerpt)] =
        [
            new("CodeReference", nameof(CodeExcerpt.CodeReference)),
            new("Text", nameof(CodeExcerpt.Text)),
            new("Id", nameof(CodeExcerpt.Id), OmitWhenNull: true)
        ],
        [typeof(CodeReference)] =
        [
            new("RepositoryKey", nameof(CodeReference.RepositoryKey)),
            new("Commit", nameof(CodeReference.Commit)),
            new("Path", nameof(CodeReference.Path)),
            new("Lines", nameof(CodeReference.Lines))
        ],
        [typeof(RepositoryKey)] = [new(ValueName, nameof(RepositoryKey.Value))],
        [typeof(LineRange)] = [new(ValueName, nameof(LineRange.Value))],
        [typeof(RevisionId)] = [new(ValueName, nameof(RevisionId.Value))],
        [typeof(VerificationObservationId)] = [new(ValueName, nameof(VerificationObservationId.Value))],
        [typeof(VerificationOutcome)] = [new(ValueName, nameof(VerificationOutcome.Value))],
        [typeof(ClaimAssessment)] = [new("Text", nameof(ClaimAssessment.Text))],
        [typeof(ChainOfEventsStep)] =
        [
            new("Description", nameof(ChainOfEventsStep.Description)),
            new("CodeExcerptId", nameof(ChainOfEventsStep.CodeExcerptId))
        ],
        [typeof(ReproductionReport)] =
        [
            new("Plan", nameof(ReproductionReport.Plan)),
            new("ExecutionRuns", nameof(ReproductionReport.ExecutionRuns)),
            new("Verification", nameof(ReproductionReport.Verification))
        ],
        [typeof(ExecutionRun)] =
        [
            new("Outcome", nameof(ExecutionRun.Outcome)),
            new("SuppliedBy", nameof(ExecutionRun.SuppliedBy)),
            new("Output", nameof(ExecutionRun.Output))
        ],
        [typeof(VerificationObservation)] =
        [
            new("Id", nameof(VerificationObservation.Id)),
            new("ConcernContentRevisionId", nameof(VerificationObservation.ConcernContentRevisionId)),
            new("SourcePin", nameof(VerificationObservation.SourcePin)),
            new("Outcome", nameof(VerificationObservation.Outcome)),
            new("RecordedAt", nameof(VerificationObservation.RecordedAt)),
            new("ReproductionDate", nameof(VerificationObservation.ReproductionDate)),
            new("SuppliedAuthority", nameof(VerificationObservation.SuppliedAuthority)),
            new("Preconditions", nameof(VerificationObservation.Preconditions)),
            new("Scope", nameof(VerificationObservation.Scope))
        ],
        [typeof(RevisionReference)] =
        [
            new("Scope", nameof(RevisionReference.Scope)),
            new("RevisionId", nameof(RevisionReference.RevisionId))
        ],
        [typeof(RepositoryAdmissionScope)] = [new("RepositoryKey", nameof(RepositoryAdmissionScope.RepositoryKey))],
        [typeof(SourcePin)] =
        [
            new("RepositoryKey", nameof(SourcePin.RepositoryKey)),
            new("Commit", nameof(SourcePin.Commit)),
            new("CodeReference", nameof(SourcePin.CodeReference))
        ],
        [typeof(Citation)] =
        [
            new("Reference", nameof(Citation.Reference)),
            new("Description", nameof(Citation.Description)),
            new("Captures", nameof(Citation.Captures))
        ],
        [typeof(DocumentCapture)] =
        [
            new("Passage", nameof(DocumentCapture.Passage)),
            new("SuppliedBy", nameof(DocumentCapture.SuppliedBy))
        ],
        [typeof(PullRequestRepository)] =
        [
            new("Provider", nameof(PullRequestRepository.Provider)),
            new("Organization", nameof(PullRequestRepository.Organization)),
            new("NativeRepositoryId", nameof(PullRequestRepository.NativeRepositoryId))
        ],
        [typeof(Contracts.FindingCommentReceipt)] =
        [
            new("operationKey", nameof(Contracts.FindingCommentReceipt.OperationKey)),
            new("findingId", nameof(Contracts.FindingCommentReceipt.FindingId)),
            new("revisionId", nameof(Contracts.FindingCommentReceipt.RevisionId)),
            new("body", nameof(Contracts.FindingCommentReceipt.Body)),
            new("placement", nameof(Contracts.FindingCommentReceipt.Placement)),
            new("status", nameof(Contracts.FindingCommentReceipt.Status)),
            new("comment", nameof(Contracts.FindingCommentReceipt.Comment)),
            new("message", nameof(Contracts.FindingCommentReceipt.Message)),
            new("postedAt", nameof(Contracts.FindingCommentReceipt.PostedAt))
        ],
        [typeof(CommentAnchorDto)] =
        [
            new("path", nameof(CommentAnchorDto.Path)),
            new("startLine", nameof(CommentAnchorDto.StartLine)),
            new("endLine", nameof(CommentAnchorDto.EndLine)),
            new("sourceRevision", nameof(CommentAnchorDto.SourceRevision))
        ],
        [typeof(CommentReferenceDto)] =
        [
            new("pullRequest", nameof(CommentReferenceDto.PullRequest)),
            new("kind", nameof(CommentReferenceDto.Kind)),
            new("commentId", nameof(CommentReferenceDto.CommentId)),
            new("threadId", nameof(CommentReferenceDto.ThreadId))
        ],
        [typeof(PullRequestLocatorDto)] =
        [
            new("repository", nameof(PullRequestLocatorDto.Repository)),
            new("reference", nameof(PullRequestLocatorDto.Reference))
        ],
        [typeof(ProviderRepositoryDto)] =
        [
            new("provider", nameof(ProviderRepositoryDto.Provider)),
            new("organization", nameof(ProviderRepositoryDto.Organization)),
            new("nativeRepositoryId", nameof(ProviderRepositoryDto.NativeRepositoryId))
        ]
    };

    // Members that are derived from stored values and are never stored themselves.
    private static readonly Dictionary<Type, string[]> s_derivedMembers = new()
    {
        [typeof(CodeExcerpt)] = [nameof(CodeExcerpt.LineCount)]
    };

    private static readonly JsonSerializerOptions s_options = CreateOptions();

    /// <summary>
    /// Writes a value as its stored document.
    /// </summary>
    /// <typeparam name="T">A type whose stored names are listed in this class.</typeparam>
    /// <param name="value">The value to store.</param>
    /// <returns>Compact JSON with the frozen names, in the frozen order.</returns>
    internal static string Write<T>(T value) => JsonSerializer.Serialize(value, s_options);

    /// <summary>
    /// Reads a stored document through the validating constructors of its type.
    /// </summary>
    /// <typeparam name="T">A type whose stored names are listed in this class.</typeparam>
    /// <param name="json">The stored document.</param>
    /// <returns>The validated value.</returns>
    /// <exception cref="JsonException">The document is not JSON of the expected shape.</exception>
    /// <exception cref="InvalidDataException">The document is the JSON null, or holds values that break a rule of its type.</exception>
    internal static T Read<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, s_options)
                ?? throw new InvalidDataException("A stored review document is missing.");
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("A stored review document breaks the rules of its type.", error);
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { PinStoredNames } }
        };
        options.Converters.Add(new EvidenceListConverterFactory());
        options.Converters.Add(new ChainOfEventsConverter());
        options.Converters.Add(new SeverityConverter());
        options.Converters.Add(new ExecutionOutcomeConverter());
        options.Converters.Add(new CommentKindConverter());
        return options;
    }

    private static void PinStoredNames(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        if (!s_members.TryGetValue(info.Type, out StoredMember[]? members))
        {
            throw new InvalidOperationException($"{info.Type.Name} has no stored document contract.");
        }

        string[] derived = s_derivedMembers.GetValueOrDefault(info.Type, []);
        var pinned = 0;
        foreach (JsonPropertyInfo property in info.Properties.ToArray())
        {
            string member = (property.AttributeProvider as MemberInfo)?.Name ?? property.Name;
            if (derived.Contains(member))
            {
                info.Properties.Remove(property);
                continue;
            }

            int index = Array.FindIndex(members, candidate => candidate.Member == member);
            if (index < 0)
            {
                throw new InvalidOperationException($"{info.Type.Name}.{member} has no stored name.");
            }

            property.Name = members[index].Stored;
            property.Order = index;
            if (members[index].OmitWhenNull)
            {
                property.ShouldSerialize = static (_, value) => value is not null;
            }

            pinned++;
        }

        if (pinned != members.Length)
        {
            throw new InvalidOperationException($"{info.Type.Name} no longer has every member its stored document lists.");
        }
    }

    private sealed record StoredMember(string Stored, string Member, bool OmitWhenNull = false);

    private sealed class EvidenceListConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(EvidenceList<>);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            Type converter = typeof(EvidenceListConverter<>).MakeGenericType(typeToConvert.GetGenericArguments());
            return (JsonConverter)Activator.CreateInstance(converter)!;
        }
    }

    // An evidence list is stored as a plain array.
    private sealed class EvidenceListConverter<T> : JsonConverter<EvidenceList<T>>
        where T : notnull
    {
        public override EvidenceList<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<T[]>(ref reader, options) ?? throw new JsonException("Evidence is missing."));

        public override void Write(Utf8JsonWriter writer, EvidenceList<T> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ToArray(), options);
    }

    // A chain of events is stored as the plain array of its steps.
    private sealed class ChainOfEventsConverter : JsonConverter<ChainOfEvents>
    {
        public override ChainOfEvents Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<ChainOfEventsStep[]>(ref reader, options) ?? throw new JsonException("Chain is missing."));

        public override void Write(Utf8JsonWriter writer, ChainOfEvents value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.Steps.ToArray(), options);
    }

    // A severity is stored with its original label, including labels the current scale no longer knows.
    private sealed class SeverityConverter : JsonConverter<Severity>
    {
        public override Severity Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(ValueName, out JsonElement value)
                || value.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(value.GetString()))
            {
                throw new JsonException("Stored severity is missing.");
            }

            return Severity.FromRetained(value.GetString()!);
        }

        public override void Write(Utf8JsonWriter writer, Severity value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString(ValueName, value.Value);
            writer.WriteEndObject();
        }
    }

    // The stored numbers are fixed here, so reordering the enum cannot change what a stored run means.
    private sealed class ExecutionOutcomeConverter : JsonConverter<ExecutionOutcome>
    {
        public override ExecutionOutcome Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int stored)
                ? stored switch
                {
                    0 => ExecutionOutcome.Reproduced,
                    1 => ExecutionOutcome.NotReproduced,
                    2 => ExecutionOutcome.Inconclusive,
                    3 => ExecutionOutcome.Blocked,
                    4 => ExecutionOutcome.NotRun,
                    _ => throw new JsonException("Stored execution outcome is not defined.")
                }
                : throw new JsonException("Stored execution outcome is not a number.");

        public override void Write(Utf8JsonWriter writer, ExecutionOutcome value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value switch
            {
                ExecutionOutcome.Reproduced => 0,
                ExecutionOutcome.NotReproduced => 1,
                ExecutionOutcome.Inconclusive => 2,
                ExecutionOutcome.Blocked => 3,
                ExecutionOutcome.NotRun => 4,
                _ => throw new JsonException("The execution outcome is not defined.")
            });
    }

    // The stored numbers are fixed here for the same reason.
    private sealed class CommentKindConverter : JsonConverter<CommentKind>
    {
        public override CommentKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int stored)
                ? stored switch
                {
                    0 => CommentKind.General,
                    1 => CommentKind.File,
                    _ => throw new JsonException("Stored comment kind is not defined.")
                }
                : throw new JsonException("Stored comment kind is not a number.");

        public override void Write(Utf8JsonWriter writer, CommentKind value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value switch
            {
                CommentKind.General => 0,
                CommentKind.File => 1,
                _ => throw new JsonException("The comment kind is not defined.")
            });
    }
}
