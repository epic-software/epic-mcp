using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Reviews.Contracts;
using Epic.Reviews.Live;

namespace Epic.Modules.Reviews.Live;

/// <summary>Each command begins with the effective account. No browser credential or caller-supplied actor is used.</summary>
internal sealed class ReviewHost(HostConnection host, HostSettings settings, TimeProvider clock)
{
    // The largest answer the PC reads from Reviews, a page of findings included.
    private const int Limit = 2_000_000;

    // The code of a 503 for a write that the storage of the host did not commit.
    private const string WriteNotCommitted = "reviews.writeNotCommitted";

    // The repeat of a write waits for the Retry-After of the answer, and this long when the answer names none.
    private static readonly TimeSpan s_pause = TimeSpan.FromSeconds(1);

    // The repeat of a write never waits longer than this, whatever the answer asks.
    private static readonly TimeSpan s_longestPause = TimeSpan.FromSeconds(5);

    /// <summary>Do not mix private rows when the same account signs in to different servers.</summary>
    internal string Scope(ReviewAccount account, Guid local) => ReviewScan.Hash(new { settings.Address.Origin, account, local });

    /// <summary>Resolve the one workspace in which the host serves Reviews to this person.</summary>
    /// <remarks>
    /// The catalog holds a single account or an array of accounts. Only an array of one names the workspace: nothing here
    /// says which of several the person means, so none is chosen for them.
    /// </remarks>
    internal async Task<ReviewAccount> AccountAsync(CancellationToken token)
    {
        const string Unreadable = "The connected host sent a Reviews catalog that this version of Epic cannot read.";
        JsonElement catalog;
        try
        {
            catalog = await SendAsync<JsonElement>("/catalog", null, token);
        }
        catch (JsonException error)
        {
            throw new ReviewValidationException(Unreadable, error);
        }

        if (catalog.ValueKind == JsonValueKind.Array)
        {
            catalog = catalog.GetArrayLength() switch
            {
                0 => throw new ReviewValidationException("The connected host offers you no workspace for Reviews. Ask its administrator for access."),
                1 => catalog[0],
                _ => throw new ReviewValidationException("The connected host offers Reviews in several workspaces. This version of Epic works with one " +
                    "and cannot tell which one you mean.")
            };
        }

        return Account(catalog) ?? throw new ReviewValidationException(Unreadable);
    }

    /// <summary>The shared projection is available without a checkout.</summary>
    internal async Task<WorkspaceFindingPage> SharedAsync(ReviewAccount account, string? cursor, CancellationToken token)
    {
        WorkspaceFindingPage page = await SendAsync<WorkspaceFindingPage>($"/workspaces/{account.WorkspaceId:D}/findings", null, token,
            cursor == null ? [] : [new("cursor", cursor)]);
        return page.Items is { Length: <= 25 } && (page.Next == null || page.Next != cursor)
            ? page : throw new ReviewValidationException("Invalid findings page.");
    }

    /// <summary>Use both identities so no scan can lend another finding its audit trail.</summary>
    internal async Task<WorkspaceFindingDetail> DetailAsync(ReviewAccount account, Guid scan, Guid finding, int? before, CancellationToken token)
    {
        WorkspaceFindingDetail detail = await SendAsync<WorkspaceFindingDetail>($"/workspaces/{account.WorkspaceId:D}/scans/{scan:D}/findings/{finding:D}",
            null, token, before == null ? [] : [new("before", before.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
        return detail.Finding is { } original && original.WorkspaceId == account.WorkspaceId && original.ScanId == scan &&
            original.FindingId == finding && detail.History is { Length: <= 25 } &&
            (detail.Before == null || (detail.Before > 1 && detail.Before < (before ?? int.MaxValue)))
            ? detail : throw new ReviewValidationException("The selected finding does not match the workspace receipt.");
    }

    /// <summary>Only replay the exact same request after an ambiguous response.</summary>
    /// <remarks>
    /// Call it inside a <see cref="SignInScope"/>, as <see cref="LiveReviews"/> does with <see cref="SignInScope.Begin"/>.
    /// Only there does a repeat of the write go out as the sign-in of its first send, or not at all. Outside every scope
    /// the repeat goes out as whoever is signed in by then.
    /// </remarks>
    internal async Task<ReviewReceipt> WriteAsync(ReviewAccount account, Guid scan, string suffix, object body, CancellationToken token)
    {
        string path = $"/workspaces/{account.WorkspaceId:D}/scans" + (suffix.Length == 0 ? "" : $"/{scan:D}/{suffix}");
        ReviewReceipt result = await SendAsync<ReviewReceipt>(path, body, token);
        if (result.Owner != account.Owner || result.ScanId != scan || (body is ScanStep step && result.Step != step))
        {
            throw new ReviewValidationException("The receipt does not match this scan.");
        }

        return result;
    }

    /// <summary>A lost reply must never create a second publication or a new model call.</summary>
    /// <remarks>
    /// Call it inside a <see cref="SignInScope"/>, as <see cref="LiveReviews"/> does with <see cref="SignInScope.Begin"/>.
    /// Only there does a repeat of the update go out as the sign-in of its first send, or not at all. Outside every scope
    /// the repeat goes out as whoever is signed in by then.
    /// </remarks>
    internal async Task<FindingReceipt> ShareAsync(ReviewAccount account, SignedUpdate signed, CancellationToken token)
    {
        string path = $"/workspaces/{account.WorkspaceId:D}/scans/{signed.Update.Finding.ScanId:D}/updates";
        FindingReceipt receipt = await SendAsync<FindingReceipt>(path, signed, token);
        return ReviewScan.Hash(receipt.Update) == ReviewScan.Hash(signed.Update) ? receipt : throw new ReviewValidationException("Approval receipt mismatch.");
    }

    private async Task<T> SendAsync<T>(string path, object? body, CancellationToken token,
        IReadOnlyList<KeyValuePair<string, string>>? query = null)
    {
        string route = "/api/reviews/v1" + path;
        HostAnswer answer = body is null ? await host.ReadAsync(route, query ?? [], "application/json", Limit, token) :
            await WriteOnceMoreAsync(route, JsonSerializer.SerializeToUtf8Bytes(body, JsonSerializerOptions.Web), token);
        if (answer.Status == 200 && answer.MediaType == "application/json" &&
            JsonSerializer.Deserialize<T>(answer.Body.Span, JsonSerializerOptions.Web) is { } result)
        {
            return result;
        }

        throw new ReviewValidationException(answer.Status switch
        {
            403 => "Check Reviews permissions and the device and repository enrollment shown in the preview.",
            404 => "The connected host does not offer Reviews v1 for this workspace.",
            409 => Refusal(answer),
            // Only a 503 that says the write did not commit names the storage. Any other 503 says nothing of the cause.
            503 => Member(answer, "code") == WriteNotCommitted
                ? "The host cannot use its storage now. Retry the same action in a moment."
                : "The connected host is unavailable now (503). Try again in a moment.",
            _ => $"The connected Reviews request failed ({answer.Status})."
        });
    }

    // The host answers an exact repeat of a Reviews write with the receipt of the first, so the same bytes go once more
    // after a lost answer or a passing failure of the host, any 503 included. Whether the host stored the first or not,
    // the repeat settles it. A lost answer is repeated at once. After a 502, 503 or 504 the repeat waits as the answer
    // asks, 1 second when it names no time and 5 seconds at most. The connection repeats a read by itself.
    private async Task<HostAnswer> WriteOnceMoreAsync(string route, byte[] json, CancellationToken token)
    {
        HostAnswer answer;
        try
        {
            answer = await host.WriteAsync(HttpMethod.Post, route, json, Limit, token);
        }
        // Only a failure of the connection or of its answer is repeated. A request refused before it left, for a changed
        // sign-in or one that cannot be renewed, is not sent again. The repeat goes out as the sign-in of the first send, or
        // not at all, only because every caller runs inside the SignInScope that LiveReviews.ExecuteAsync begins, and a scan
        // that it starts in the background inherits that scope. HostConnection begins a scope of its own only when there is
        // none, and that scope ends with its one request, so without the outer scope the repeat would go out as whoever is
        // signed in by then.
        catch (HostUnavailableException failure) when (!token.IsCancellationRequested &&
            failure.Reason is HostUnavailableReason.NoConnection or HostUnavailableReason.NoAnswer or HostUnavailableReason.TimedOut)
        {
            return await host.WriteAsync(HttpMethod.Post, route, json, Limit, token);
        }

        if (answer.Status is not (502 or 503 or 504))
        {
            return answer;
        }

        TimeSpan wait = answer.RetryAfter ?? s_pause;
        await Task.Delay(wait < s_longestPause ? wait : s_longestPause, clock, token);
        return await host.WriteAsync(HttpMethod.Post, route, json, Limit, token);
    }

    // A refused publication names its reason, in words that hold for every refusal the host gives that reason for. A
    // refused queue or progress step names none and keeps the general advice.
    private static string Refusal(HostAnswer answer) => Member(answer, "reason") switch
    {
        "InvalidProjection" => "The host could not match this approval to the scan and the device that signed it. Refresh Live review and approve again.",
        "InvalidTransition" => "The host does not accept this state at this point, or the update does not repeat the facts of the check it " +
            "builds on. Refresh Live review to see the current state.",
        "InsufficientEvidence" => "The host does not accept the evidence for this change: it is incomplete, does not fit the new state, or is " +
            "weaker, older or already used. Run a new independent check of a commit that was not checked before.",
        "VersionConflict" => "The host holds another version of this finding or of this flag, expects another version number, or does not " +
            "have this scan for your account. Refresh Live review before you approve again.",
        "VersionLimit" => "This finding has reached the most versions the host keeps. Start a new scan to share later changes.",
        _ => "The scan or its approval changed. Refresh Live review."
    };

    // An account with a workspace and an owner, or null when the element holds anything else.
    private static ReviewAccount? Account(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty("workspaceId", out JsonElement workspace) && workspace.ValueKind == JsonValueKind.String &&
        workspace.TryGetGuid(out Guid id) && id != Guid.Empty &&
        element.TryGetProperty("owner", out JsonElement owner) && owner.ValueKind == JsonValueKind.String &&
        owner.GetString() is { } subject && !string.IsNullOrWhiteSpace(subject) ? new(id, subject) : null;

    // A text member of a JSON object body, or null when the body has none.
    private static string? Member(HostAnswer answer, string name)
    {
        if (answer.MediaType != "application/json")
        {
            return null;
        }

        try
        {
            using var body = JsonDocument.Parse(answer.Body);
            return body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty(name, out JsonElement member) &&
                member.ValueKind == JsonValueKind.String ? member.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Only the signed-in Windows account that created this device key can sign the approved projection.</summary>
internal sealed class ReviewDevice : IDisposable
{
    private readonly ECDsa _key;

    /// <summary>A test can supply an ephemeral key without changing the user's key store.</summary>
    internal ReviewDevice(ECDsa key) => _key = key;

    /// <summary>Save the device key in the current user's key store, outside the database.</summary>
    internal ReviewDevice()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new ReviewValidationException("This pilot needs Windows device key storage.");
        }

        const string Name = "Epic.ConnectedReviews.v1";
        using CngKey key = CngKey.Exists(Name) ? CngKey.Open(Name) : CngKey.Create(CngAlgorithm.ECDsaP256, Name);
        _key = new ECDsaCng(key);
    }

    /// <summary>Publish only the verification half of the device key.</summary>
    internal string PublicKey => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    /// <summary>The administrator enrolls this fingerprint against the user and repository.</summary>
    internal string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PublicKey)));

    /// <summary>Sign the projection recomputed locally, never a browser-supplied record.</summary>
    internal SignedUpdate Approve(ReviewScan scan, FlagReview track, string? digest)
    {
        if (scan.Manifest.PublicKey != PublicKey || track.Preview is not { } preview || track.ApprovalDigest != digest ||
            preview.Finding.Owner != scan.Account.Owner || preview.Finding.ScanId != scan.Manifest.ScanId)
        {
            throw new ReviewValidationException("Review the current finding before sharing it.");
        }

        return new(preview, Convert.ToBase64String(_key.SignData(JsonSerializer.SerializeToUtf8Bytes(preview, JsonSerializerOptions.Web),
            HashAlgorithmName.SHA256)));
    }

    /// <summary>A click applies only to the exact preview digest.</summary>
    internal Approval Sign(ReviewScan scan, string? preview)
    {
        if (scan.Finding is not { } finding || scan.Verification?.Result.Verdict != "confirmed" ||
            scan.Step.Phase != "Completed" || scan.Manifest.PublicKey != PublicKey ||
            preview != scan.Step.ProjectionHash || preview != ReviewScan.Hash(finding))
        {
            throw new ReviewValidationException("Open a new preview of a verified private Finding on the initiating PC.");
        }

        return new(finding, Convert.ToBase64String(_key.SignData(JsonSerializer.SerializeToUtf8Bytes(finding, JsonSerializerOptions.Web), HashAlgorithmName.SHA256)));
    }

    /// <inheritdoc />
    public void Dispose() => _key.Dispose();
}
