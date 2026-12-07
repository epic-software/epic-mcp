using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Epic.Diagnostics;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Reads and writes JSON with the type information its caller chose, so a malformed answer becomes one typed
/// failure instead of an exception from a property access.
/// </summary>
internal static class GitHubJson
{
    internal static HttpContent Write<T>(T value, JsonTypeInfo<T> typeInfo) => JsonContent.Create(value, typeInfo);

    /// <summary>
    /// Leaves cancellation and the deadline to the operation, which knows whose token was cancelled.
    /// </summary>
    internal static async Task<T> ReadAsync<T>(
        HttpResponseMessage response,
        JsonTypeInfo<T> typeInfo,
        bool isWrite,
        Activity? activity,
        CancellationToken cancellationToken)
    {
        try
        {
            Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonSerializer.DeserializeAsync(stream, typeInfo, cancellationToken).ConfigureAwait(false)
                    ?? throw GitHubFailure.InvalidResponse(isWrite);
            }
        }
        catch (Exception error) when (error is JsonException or NotSupportedException
            || (isWrite && error is IOException or HttpRequestException))
        {
            if (activity is not null)
            {
                OperationFailure.Describe(activity, error, typeInfo);
            }

            throw GitHubFailure.InvalidResponse(isWrite);
        }
    }

    /// <summary>
    /// Reads the <c>message</c> of GitHub's error body, or nothing when the body is not such an object.
    /// </summary>
    internal static async Task<string?> ReadErrorMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                using JsonDocument document = await JsonDocument.ParseAsync(
                    stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                return document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("message", out JsonElement message)
                    && message.ValueKind == JsonValueKind.String
                    ? message.GetString()
                    : null;
            }
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            return null;
        }
    }
}
