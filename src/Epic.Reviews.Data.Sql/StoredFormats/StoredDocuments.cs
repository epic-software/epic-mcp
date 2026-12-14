using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Epic.Reviews.Data.Sql.StoredFormats.Converters;
using Epic.Reviews.Domain;

namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// Reads and writes the JSON documents that review rows store.
/// </summary>
/// <remarks>
/// <see cref="StoredDocumentContract"/> freezes the names and their order; the converters in this folder freeze
/// the encodings. The serializer options are built once and shared, so calls are safe from any thread.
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

    /// <summary>
    /// Allows the inventory to read a retained path without loading excerpt text.
    /// </summary>
    internal const string FirstExcerptPath = "$.CodeExcerpts[0].CodeReference.Path";

    /// <summary>
    /// Keeps the authored coordinates beside the path in the inventory.
    /// </summary>
    internal const string FirstExcerptLinesPath = "$.CodeExcerpts[0].CodeReference.Lines.Value";

    private static readonly JsonSerializerOptions s_options = CreateOptions();

    /// <summary>
    /// Writes a value as its stored document.
    /// </summary>
    /// <typeparam name="T">A type whose stored names are listed in <see cref="StoredDocumentContract"/>.</typeparam>
    /// <param name="value">The value to store.</param>
    /// <returns>Compact JSON with the frozen names, in the frozen order.</returns>
    internal static string Write<T>(T value) => JsonSerializer.Serialize(value, s_options);

    /// <summary>
    /// Reads a stored document through the validating constructors of its type.
    /// </summary>
    /// <typeparam name="T">A type whose stored names are listed in <see cref="StoredDocumentContract"/>.</typeparam>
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
        catch (Exception error) when (error is ReviewRuleException or ArgumentException)
        {
            throw new InvalidDataException("A stored review document breaks the rules of its type.", error);
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { StoredDocumentContract.Pin } }
        };
        options.Converters.Add(new EvidenceListConverterFactory());
        options.Converters.Add(new ChainOfEventsConverter());
        options.Converters.Add(new SeverityConverter());
        options.Converters.Add(new ExecutionOutcomeConverter());
        options.Converters.Add(new CommentKindConverter());
        options.Converters.Add(new FindingCommentStatusConverter());
        options.Converters.Add(new FindingIssueStatusConverter());
        options.Converters.Add(new RepositoryVisibilityConverter());
        return options;
    }
}
