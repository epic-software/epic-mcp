using System.Text.Json;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Sql.StoredFormats;

/// <summary>
/// Formats the stored document that holds a provider's own identity of a repository.
/// </summary>
/// <remarks>
/// The document is a JSON object with three text members whose names are frozen here. They do not follow
/// the names of a C# type, so a rename cannot change how retained rows are read or written.
/// </remarks>
internal static class StoredProviderIdentity
{
    private const string Provider = "Provider";
    private const string Organization = "Organization";
    private const string NativeRepositoryId = "NativeRepositoryId";
    private const string Invalid = "A stored repository remote holds an invalid provider identity.";

    /// <summary>
    /// Reads the provider identity of a stored remote.
    /// </summary>
    /// <param name="stored">The stored document, or null for a remote whose identity is unresolved.</param>
    /// <returns>The provider identity, or null when the remote has none.</returns>
    /// <exception cref="InvalidDataException">
    /// The document is not JSON, is not an object, or lacks one of the three members as nonblank text.
    /// </exception>
    internal static ProviderRepositoryDto? Read(string? stored)
    {
        if (stored is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(stored);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Null
                ? null
                : new ProviderRepositoryDto(Text(root, Provider), Text(root, Organization), Text(root, NativeRepositoryId));
        }
        catch (JsonException error)
        {
            throw new InvalidDataException(Invalid, error);
        }
    }

    /// <summary>Writes the verified identity using the frozen member names.</summary>
    internal static string Write(ProviderRepositoryDto identity) => JsonSerializer.Serialize(new Dictionary<string, string>
    {
        [Provider] = identity.Provider,
        [Organization] = identity.Organization,
        [NativeRepositoryId] = identity.NativeRepositoryId
    });

    private static string Text(JsonElement document, string name) =>
        document.ValueKind == JsonValueKind.Object
        && document.TryGetProperty(name, out JsonElement member)
        && member.ValueKind == JsonValueKind.String
        && member.GetString() is { } text
        && !string.IsNullOrWhiteSpace(text)
            ? text
            : throw new InvalidDataException(Invalid);
}
