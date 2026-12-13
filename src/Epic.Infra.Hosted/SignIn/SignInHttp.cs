using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Epic.Infra.Hosted.Http;

namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// Sends the requests of a sign-in: for metadata and to a token endpoint. None of them carries an access token.
/// </summary>
/// <remarks>
/// It uses the transport of the host connection, so the same rules hold: no redirect is followed, no cookie is kept,
/// and an answer has a time and a size limit. An address without TLS is refused before anything is sent. A request
/// without a usable answer is reported with the name of the server that was asked, which is often not the host.
/// </remarks>
/// <param name="transport">The HTTP client.</param>
internal sealed partial class SignInHttp(HostTransport transport)
{
    private const int MaximumAnswerBytes = 256 * 1024;

    internal Task<SignInAnswer> GetAsync(Uri address, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, address, null, cancellationToken);

    internal Task<SignInAnswer> PostFormAsync(Uri address, IEnumerable<KeyValuePair<string, string>> form, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, address, form, cancellationToken);

    private async Task<SignInAnswer> SendAsync(HttpMethod method, Uri address, IEnumerable<KeyValuePair<string, string>>? form,
        CancellationToken cancellationToken)
    {
        if (!address.IsAbsoluteUri || address.Scheme != Uri.UriSchemeHttps)
        {
            throw new HostSignInException($"A sign-in address does not use HTTPS: {Shown(address)}.");
        }

        using var request = new HttpRequestMessage(method, address);
        request.Headers.Accept.Add(new("application/json"));
        if (form is not null)
        {
            request.Content = new FormUrlEncodedContent(form);
        }

        try
        {
            return await transport.ExchangeAsync(request, MaximumAnswerBytes,
                static (response, body) => new SignInAnswer((int)response.StatusCode, MetadataAddress(response.Headers.WwwAuthenticate), Json(body)),
                cancellationToken).ConfigureAwait(false);
        }
        catch (HostUnavailableException unavailable)
        {
            throw new HostUnavailableException(unavailable.Reason, Shown(address), unavailable.InnerException);
        }
    }

    /// <summary>
    /// Gives an address as a person may read it: the scheme, the host name in its ASCII form and the port. An address can
    /// come from the metadata of a host or an authorization server, and any other part of it can hold a value that one of
    /// them was sent, such as a token.
    /// </summary>
    internal static string Shown(Uri address)
    {
        if (!address.IsAbsoluteUri)
        {
            return "a relative address";
        }

        string host = address.HostNameType == UriHostNameType.Dns ? address.IdnHost : address.Host;
        return address.IsDefaultPort
            ? $"{address.Scheme}://{host}"
            : string.Create(CultureInfo.InvariantCulture, $"{address.Scheme}://{host}:{address.Port}");
    }

    // RFC 9728, section 5.1: a resource names its metadata in the resource_metadata parameter of a Bearer challenge.
    private static string? MetadataAddress(HttpHeaderValueCollection<AuthenticationHeaderValue> challenges) => challenges
        .Where(static challenge => string.Equals(challenge.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) && challenge.Parameter is not null)
        .Select(static challenge => ResourceMetadata().Match(challenge.Parameter!))
        .Where(static match => match.Success)
        .Select(static match => match.Groups[1].Value)
        .FirstOrDefault();

    private static JsonElement? Json(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex("""(?:^|[\s,])resource_metadata\s*=\s*"([^"]*)"\s*(?:,|$)""", RegexOptions.CultureInvariant)]
    private static partial Regex ResourceMetadata();
}

/// <summary>
/// An answer to a request of a sign-in.
/// </summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="MetadataAddress">The address of sign-in metadata that a challenge names, if the answer has one.</param>
/// <param name="Json">The JSON object of the body, if the body is one.</param>
/// <remarks>
/// The body comes from a host or an authorization server and is untrusted. Reading one of its members throws
/// <see cref="HostSignInException"/> when the body holds text that is no Unicode, such as half of a surrogate pair. The
/// parser checks the grammar of JSON only and lets that pass.
/// </remarks>
internal sealed record SignInAnswer(int Status, string? MetadataAddress, JsonElement? Json)
{
    /// <summary>
    /// Describes the answer without its body, which can hold tokens, so that it can appear in a log or a message.
    /// </summary>
    /// <returns>The status.</returns>
    public override string ToString() => $"answer of a sign-in with status {Status}";

    /// <summary>
    /// Reads a member that is a string.
    /// </summary>
    internal string? Text(string name) =>
        Member(name, static value => value.ValueKind == JsonValueKind.String ? value.GetString() : null);

    /// <summary>
    /// Reads a member that is a list of strings. A list with anything else in it counts as absent.
    /// </summary>
    internal IReadOnlyList<string>? Texts(string name) => Member<IReadOnlyList<string>>(name, static value =>
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var texts = new List<string>();
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            texts.Add(item.GetString()!);
        }

        return texts;
    });

    /// <summary>
    /// Reads a member that is <see langword="true"/>.
    /// </summary>
    internal bool Flag(string name) => Member(name, static value => value.ValueKind == JsonValueKind.True);

    /// <summary>
    /// Reads a member that is a number of seconds, as a number or as digits in a string.
    /// </summary>
    internal TimeSpan? Seconds(string name) => Member<TimeSpan?>(name, static value =>
    {
        long seconds = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out long number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out long digits) => digits,
            _ => 0
        };
        return seconds is > 0 and <= 366L * 24 * 60 * 60 ? TimeSpan.FromSeconds(seconds) : null;
    });

    // Text that is no Unicode fails where it is decoded: in the value that is read, and already in the search for the
    // member, which decodes the names that are written with an escape.
    private T? Member<T>(string name, Func<JsonElement, T?> read)
    {
        try
        {
            return Json is { } json && json.TryGetProperty(name, out JsonElement value) ? read(value) : default;
        }
        catch (InvalidOperationException undecodable)
        {
            throw new HostSignInException($"An answer of the sign-in (status {Status}) holds text that is not valid Unicode, so local Epic "
                + "cannot read it.", undecodable);
        }
    }
}
