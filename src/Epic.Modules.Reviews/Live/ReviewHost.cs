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
internal sealed class ReviewHost(HostConnection host, HostSettings settings)
{
    /// <summary>Do not mix private rows when the same account signs in to different servers.</summary>
    internal string Scope(ReviewAccount account, Guid local) => ReviewScan.Hash(new { settings.Address.Origin, account, local });

    /// <summary>Resolve the one connected workspace of the pilot deployment.</summary>
    internal Task<ReviewAccount> AccountAsync(CancellationToken token) => SendAsync<ReviewAccount>("/catalog", null, token);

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
    internal async Task<ReviewReceipt> WriteAsync(ReviewAccount account, Guid scan, string suffix, object body, CancellationToken token)
    {
        string path = $"/workspaces/{account.WorkspaceId:D}/scans" + (suffix.Length == 0 ? "" : $"/{scan:D}/{suffix}");
        ReviewReceipt result;
        try
        {
            result = await SendAsync<ReviewReceipt>(path, body, token);
        }
        catch (HostUnavailableException) when (!token.IsCancellationRequested)
        {
            result = await SendAsync<ReviewReceipt>(path, body, token);
        }

        if (result.Owner != account.Owner || result.ScanId != scan || (body is ScanStep step && result.Step != step))
        {
            throw new ReviewValidationException("The receipt does not match this scan.");
        }

        return result;
    }

    /// <summary>A lost reply must never create a second publication or a new model call.</summary>
    internal async Task<FindingReceipt> ShareAsync(ReviewAccount account, SignedUpdate signed, CancellationToken token)
    {
        string path = $"/workspaces/{account.WorkspaceId:D}/scans/{signed.Update.Finding.ScanId:D}/updates";
        FindingReceipt receipt;
        try
        {
            receipt = await SendAsync<FindingReceipt>(path, signed, token);
        }
        catch (HostUnavailableException) when (!token.IsCancellationRequested)
        {
            receipt = await SendAsync<FindingReceipt>(path, signed, token);
        }

        return ReviewScan.Hash(receipt.Update) == ReviewScan.Hash(signed.Update) ? receipt : throw new ReviewValidationException("Approval receipt mismatch.");
    }

    private async Task<T> SendAsync<T>(string path, object? body, CancellationToken token,
        IReadOnlyList<KeyValuePair<string, string>>? query = null)
    {
        const int Limit = 2_000_000;
        string route = "/api/reviews/v1" + path;
        HostAnswer answer = body is null ? await host.ReadAsync(route, query ?? [], "application/json", Limit, token) :
            await host.WriteAsync(HttpMethod.Post, route, JsonSerializer.SerializeToUtf8Bytes(body, JsonSerializerOptions.Web), Limit, token);
        if (answer.Status == 200 && answer.MediaType == "application/json" &&
            JsonSerializer.Deserialize<T>(answer.Body.Span, JsonSerializerOptions.Web) is { } result)
        {
            return result;
        }

        throw new ReviewValidationException(answer.Status switch
        {
            403 => "Check Reviews permissions and the device and repository enrollment shown in the preview.",
            404 => "The connected host does not offer Reviews v1 for this workspace.",
            409 => "The scan or its approval changed. Refresh Live review.",
            _ => $"The connected Reviews request failed ({answer.Status})."
        });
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
