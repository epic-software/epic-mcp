using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Epic.Index.Data.Sql.StoredFormats;

/// <summary>
/// Reads and writes the JSON documents that Index rows store.
/// </summary>
/// <remarks>
/// <see cref="StoredDocumentContract"/> freezes the names and their order, so a document does not change
/// when a member of its type is renamed. Reading is strict: a member the type requires must be present
/// and must not be null. A member the type makes optional may be absent, which is how a row written
/// before that member existed is still read. The serializer options are built once and shared, so calls
/// are safe from any thread.
/// </remarks>
internal static class StoredDocuments
{
    /// <summary>
    /// The stored document of a list without entries, for queries that test for it in place.
    /// </summary>
    internal const string EmptyList = "[]";

    private static readonly JsonSerializerOptions s_options = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { StoredDocumentContract.Pin } },
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    /// <summary>
    /// Writes a value as its stored document.
    /// </summary>
    /// <typeparam name="T">A type whose stored names are listed in <see cref="StoredDocumentContract"/>, or an array of one.</typeparam>
    /// <param name="value">The value to store.</param>
    /// <returns>Compact JSON with the frozen names, in the frozen order.</returns>
    internal static string Write<T>(T value) => JsonSerializer.Serialize(value, s_options);

    /// <summary>
    /// Reads a stored document.
    /// </summary>
    /// <typeparam name="T">A type whose stored names are listed in <see cref="StoredDocumentContract"/>.</typeparam>
    /// <param name="json">The stored document.</param>
    /// <returns>The value the document holds.</returns>
    /// <exception cref="JsonException">The document is not JSON of the expected shape, or lacks a required member.</exception>
    /// <exception cref="InvalidDataException">The document is the JSON null.</exception>
    internal static T Read<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, s_options) ?? throw new InvalidDataException("A stored Index document is missing.");

    /// <summary>
    /// Reads a stored list.
    /// </summary>
    /// <typeparam name="T">The type of an entry, whose stored names are listed in <see cref="StoredDocumentContract"/>.</typeparam>
    /// <param name="json">The stored document.</param>
    /// <returns>The entries in stored order. Empty for <see cref="EmptyList"/>.</returns>
    /// <exception cref="JsonException">The document is not JSON of the expected shape, or an entry lacks a required member.</exception>
    /// <exception cref="InvalidDataException">The document, or one of its entries, is the JSON null.</exception>
    internal static T[] ReadList<T>(string json) where T : class
    {
        T[] entries = Read<T[]>(json);
        return Array.Exists(entries, entry => entry is null)
            ? throw new InvalidDataException("A stored Index list holds an empty entry.")
            : entries;
    }
}
