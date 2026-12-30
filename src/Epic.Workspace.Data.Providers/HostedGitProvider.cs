using System.Globalization;
using System.Text;
using System.Text.Json;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Hides provider routing and object formats from the evidence reader.
/// </summary>
internal interface IHostedGitProvider
{
    /// <summary>
    /// Lists each repository the admitted provider endpoint can discover through this connection.
    /// </summary>
    Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken);
    /// <summary>
    /// Lists one page of the repositories, checking the cursor before it asks for a credential.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="cursor">Null for the first page, or the text a caller passed as the cursor of a next one.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<HostedRepositoryPage> ListPageAsync(WorkspaceProviderConnection connection, string? cursor, CancellationToken cancellationToken);
    /// <summary>
    /// Resolves an authored locator through the selected connection.
    /// </summary>
    Task<ResolvedHostedRepository> FindAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken);
    /// <summary>
    /// Resolves the stable repository ID after a name or locator change.
    /// </summary>
    Task<ResolvedHostedRepository> FindByIdAsync(WorkspaceProviderConnection connection, string repositoryId, CancellationToken cancellationToken);
    /// <summary>
    /// Checks current code-read access independently of retained data.
    /// </summary>
    Task VerifyReadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, CancellationToken cancellationToken);
    /// <summary>
    /// Supplies the repository's browser routes from its verified metadata.
    /// </summary>
    HostedRepositoryBrowserAddress BrowserAddress(WorkspaceProviderConnection connection, ResolvedHostedRepository repository);
    /// <summary>
    /// Looks for the exact commit through the repository's native ID.
    /// </summary>
    /// <returns>A confirmed match, or null when the provider reports the commit absent or hidden.</returns>
    /// <exception cref="WorkspaceProviderException">The request failed or the response did not confirm the requested commit.</exception>
    Task<HostedCommitMatch?> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, string commit, CancellationToken cancellationToken);
    /// <summary>
    /// Reads a fully qualified branch and verifies the returned reference.
    /// </summary>
    Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string reference, CancellationToken cancellationToken);
    /// <summary>
    /// Reads a single file and its last change starting from the pinned commit.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="repository">The repository resolved through that connection.</param>
    /// <param name="commit">The full ID of the pinned commit.</param>
    /// <param name="path">The forward-slash path of the file in the repository.</param>
    /// <param name="sizeLimit">The largest file accepted, in bytes.</param>
    /// <param name="objects">The objects already read in this inspection. Pass one instance for all its files.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<GitFileAtCommit> ReadFileAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit, string path,
        int sizeLimit, GitObjectMemo objects, CancellationToken cancellationToken);
    /// <summary>
    /// Lists every branch with its head commit, or fails when the provider does not complete the list.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="repository">The repository resolved through that connection.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<HostedBranch[]> ListBranchesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
        CancellationToken cancellationToken);
    /// <summary>
    /// Lists the entries below one folder at the pinned commit.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="repository">The repository resolved through that connection.</param>
    /// <param name="commit">The full ID of the pinned commit, in lowercase.</param>
    /// <param name="request">The folder as validated path segments joined by a slash, the depth and the size accepted.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<HostedTree> ReadTreeAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedTreeRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// Lists one page of the automated runs, or refuses when this reader has no runs read for the provider.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="repository">The repository resolved through that connection.</param>
    /// <param name="page">The number of the page, from 1 to <see cref="HostedRunPage.MaximumPage"/>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<HostedRunPage> ListRunsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, int page,
        CancellationToken cancellationToken);
    /// <summary>
    /// Reads one automated run with every job of its attempt, or refuses when this reader has no runs read for the
    /// provider.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="repository">The repository resolved through that connection.</param>
    /// <param name="runId">The positive ID of the run.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<HostedRunDetail> ReadRunAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, long runId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Names the access of a hosted repository read, so both providers ask for the same credential for the same
/// read.
/// </summary>
internal static class HostedReadAccess
{
    /// <summary>
    /// Asks for a credential that finds repositories the read does not know yet: a list of candidates, or a
    /// repository by its name.
    /// </summary>
    internal static ProviderCredentialRequest Discover(WorkspaceProviderConnection connection) =>
        new(connection, ProviderAccessKind.Discover, []);

    /// <summary>
    /// Asks for a credential that reads who one repository is, by its native ID.
    /// </summary>
    internal static ProviderCredentialRequest Discover(WorkspaceProviderConnection connection, string nativeRepositoryId) =>
        new(connection, ProviderAccessKind.Discover, [nativeRepositoryId]);

    /// <summary>
    /// Asks for a credential that reads the code of one repository: its branches, commits, trees and files.
    /// </summary>
    internal static ProviderCredentialRequest Code(WorkspaceProviderConnection connection, string nativeRepositoryId) =>
        new(connection, ProviderAccessKind.Code, [nativeRepositoryId]);

    /// <summary>
    /// Asks for a credential that reads the automated runs of one repository and their jobs.
    /// </summary>
    internal static ProviderCredentialRequest Runs(WorkspaceProviderConnection connection, string nativeRepositoryId) =>
        new(connection, ProviderAccessKind.Runs, [nativeRepositoryId]);
}

/// <summary>
/// Supplies exact Git blob bytes alongside the file's change identity.
/// </summary>
internal sealed record GitFileAtCommit(byte[] Bytes, string LastChange);

/// <summary>
/// Remembers the immutable Git objects read during one inspection of one repository.
/// </summary>
/// <remarks>
/// Keys name objects by their content hash, so a remembered object cannot go stale. An instance belongs
/// to one inspection and one repository, is used by one caller at a time and is not safe for concurrent use.
/// </remarks>
internal sealed class GitObjectMemo
{
    private readonly Dictionary<string, JsonElement> _objects = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the remembered object, or reads and remembers it.
    /// </summary>
    /// <param name="key">The kind and content hash of the object, for example <c>tree:abc</c>.</param>
    /// <param name="read">Reads the object from the provider. A failed read is not remembered.</param>
    internal async Task<JsonElement> GetAsync(string key, Func<Task<JsonElement>> read)
    {
        if (!_objects.TryGetValue(key, out JsonElement found))
        {
            found = await read().ConfigureAwait(false);
            _objects[key] = found;
        }

        return found;
    }
}

/// <summary>
/// Keeps provider JSON failures at the transport boundary.
/// </summary>
internal static class HostedGitJson
{
    /// <summary>
    /// Returns a required string from a provider object.
    /// </summary>
    internal static string Text(JsonElement value, string name)
    {
        try
        {
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property)
                && property.ValueKind == JsonValueKind.String && property.GetString() is { Length: > 0 } text)
            {
                return text;
            }
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            // Text that cannot be decoded is reported like text that is missing.
            throw WorkspaceProviderException.InvalidMetadata("The provider returned incomplete repository metadata.", error);
        }

        throw WorkspaceProviderException.InvalidMetadata("The provider returned incomplete repository metadata.");
    }

    /// <summary>
    /// Requires a complete Git object ID before it enters a provider route.
    /// </summary>
    internal static string ObjectId(JsonElement value, string name)
    {
        string id = Text(value, name);
        return GitObjectId.IsFull(id) ? id.ToLowerInvariant()
            : throw WorkspaceProviderException.InvalidMetadata("The provider returned an invalid Git object identity.");
    }

    /// <summary>
    /// Confirms that the returned commit is the one the caller requested.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The returned object ID is missing, malformed or different.</exception>
    internal static void RequireCommit(JsonElement value, string name, string expected, string providerName)
    {
        if (ObjectId(value, name) != expected)
        {
            throw WorkspaceProviderException.Unavailable($"{providerName} returned a different commit.");
        }
    }

    /// <summary>
    /// Reads an optional browser URL, discarding malformed link metadata after commit verification succeeds.
    /// </summary>
    internal static Uri? ReadCommitUrl(JsonElement commit, string propertyName)
    {
        if (!commit.TryGetProperty(propertyName, out JsonElement property) || property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? value;
        try
        {
            value = property.GetString();
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            // An undecodable URL cannot undo the independent verification of the commit ID.
            return null;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out Uri? url) ? url : null;
    }

    /// <summary>
    /// Requires an object member in the provider response.
    /// </summary>
    internal static JsonElement Member(JsonElement value, string name)
    {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property))
        {
            return property;
        }

        throw WorkspaceProviderException.InvalidMetadata("The provider returned incomplete repository metadata.");
    }

    /// <summary>
    /// Validates the shape of a collection before an adapter enumerates it.
    /// </summary>
    internal static JsonElement.ArrayEnumerator Array(JsonElement value, string name) => Array(Member(value, name));

    /// <summary>
    /// Validates a response whose root is a collection.
    /// </summary>
    internal static JsonElement.ArrayEnumerator Array(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray()
            : throw WorkspaceProviderException.InvalidMetadata("The provider returned an invalid metadata collection.");

    /// <summary>
    /// Reads a provider flag when present, without interpreting an invalid flag as false.
    /// </summary>
    internal static bool Flag(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw WorkspaceProviderException.InvalidMetadata("The provider returned invalid repository metadata.");
        }

        return value.TryGetProperty(name, out JsonElement flag) ? flag.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw WorkspaceProviderException.InvalidMetadata("The provider returned an invalid metadata flag.")
        } : false;
    }

    /// <summary>
    /// Returns a string from a provider object when it is present and usable, for a fact a read can do without.
    /// </summary>
    internal static string? OptionalText(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out JsonElement property)
            || property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return property.GetString() is { Length: > 0 } text && !text.Any(char.IsControl) ? text : null;
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            // Text that cannot be decoded is as good as absent for a fact the read can do without.
            return null;
        }
    }

    /// <summary>
    /// Returns usable text of at most the given length in UTF-16 units, for a fact a read can do without. Longer text
    /// is as good as absent, because a part of it would be another fact. So is text in which no character shows, text
    /// with a character that reorders or breaks the line it is shown in, and text with a tag character, with an ignorable
    /// code point reserved beside the tag characters, or with a variation selector that stands first or directly after
    /// another one, which a person does not see and a program that reads the text does.
    /// Other format characters pass inside visible text, such as the zero-width joiner, which emoji and several scripts
    /// need.
    /// </summary>
    internal static string? OptionalText(JsonElement value, string name, int maximumLength) =>
        OptionalText(value, name) is { } text && text.Length <= maximumLength && text.EnumerateRunes().Any(Shows)
            && !text.Any(RearrangesLine) && !text.EnumerateRunes().Any(IsTag) && !HasStraySelector(text) ? text : null;

    /// <summary>
    /// Tells whether a person sees the character on its own: it is no white space, control or format character, no
    /// nonspacing or enclosing mark, which every variation selector is, and none of the letters and symbols of Unicode
    /// that are drawn blank: the Hangul fillers, the empty Braille pattern and the musical null notehead.
    /// </summary>
    private static bool Shows(Rune character) => !Rune.IsWhiteSpace(character)
        && Rune.GetUnicodeCategory(character) is not (UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
        && character.Value is not (0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800 or 0x1D159);

    /// <summary>
    /// Tells whether a variation selector stands first or directly after another one. It varies no character there, and
    /// a run of selectors can carry hidden text.
    /// </summary>
    private static bool HasStraySelector(string text)
    {
        bool hasBase = false;
        foreach (Rune character in text.EnumerateRunes())
        {
            bool isSelector = IsVariationSelector(character);
            if (isSelector && !hasBase)
            {
                return true;
            }

            hasBase = !isSelector;
        }

        return false;
    }

    /// <summary>
    /// Recognizes the variation selectors of Unicode: the common ones, those of ideographs and the Mongolian ones.
    /// </summary>
    private static bool IsVariationSelector(Rune character) => character.Value is (>= 0xFE00 and <= 0xFE0F)
        or (>= 0xE0100 and <= 0xE01EF) or (>= 0x180B and <= 0x180D) or 0x180F;

    /// <summary>
    /// Recognizes the tag characters of Unicode, which can carry hidden text, and the code points that Unicode reserves
    /// as ignorable on both sides of the variation selectors beside them, which are drawn as little. The flags of a few
    /// regions use tag characters too.
    /// </summary>
    private static bool IsTag(Rune character) => character.Value is (>= 0xE0000 and <= 0xE00FF)
        or (>= 0xE01F0 and <= 0xE0FFF);

    /// <summary>
    /// Recognizes the bidirectional control characters and the line and paragraph separators of Unicode.
    /// </summary>
    private static bool RearrangesLine(char character) => character is '\u061C' or '\u200E' or '\u200F'
        or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u2028' or '\u2029';

    /// <summary>
    /// Returns a positive whole number from a provider object, or null when it is absent or anything else.
    /// </summary>
    internal static long? OptionalPositiveNumber(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property)
            && property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out long number) && number > 0
            ? number
            : null;

    /// <summary>
    /// Returns a time from a provider object when it is an ISO 8601 date and time with an offset, for a fact a read
    /// can do without. Without an offset the text names no moment, so it counts as absent.
    /// </summary>
    internal static DateTimeOffset? OptionalTime(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out JsonElement property)
            || property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return property.TryGetDateTime(out DateTime stated) && stated.Kind != DateTimeKind.Unspecified
                && property.TryGetDateTimeOffset(out DateTimeOffset moment) ? moment : null;
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            // Text that cannot be decoded states no time.
            return null;
        }
    }

    /// <summary>
    /// Returns a positive whole number as decimal text, the form of a GitHub ID, or null for any other value.
    /// </summary>
    internal static string? NumericId(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long id) && id > 0
            ? id.ToString(CultureInfo.InvariantCulture)
            : null;

    /// <summary>
    /// Returns a GUID in lowercase with hyphens, the form of an Azure DevOps ID, or null for text that is no GUID
    /// and for the empty one.
    /// </summary>
    internal static string? GuidId(string? value) => Guid.TryParse(value, out Guid id) && id != Guid.Empty ? id.ToString("D") : null;

    /// <summary>
    /// Reads the visibility a provider states as text. Only the exact text <c>public</c> is public. Null means the
    /// member is absent or is not text.
    /// </summary>
    internal static HostedRepositoryVisibility? Visibility(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out JsonElement property)
            || property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return property.GetString() == "public" ? HostedRepositoryVisibility.Public : HostedRepositoryVisibility.Private;
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            // Text that cannot be decoded states nothing usable.
            return null;
        }
    }

    /// <summary>
    /// Returns the first entry of a capped history response.
    /// </summary>
    internal static JsonElement First(JsonElement values)
    {
        if (values.ValueKind == JsonValueKind.Array && values.GetArrayLength() != 0)
        {
            return values[0];
        }

        throw WorkspaceProviderException.Unavailable("The provider did not return verifiable file history.");
    }
}
