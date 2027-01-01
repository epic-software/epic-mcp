using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Epic.Reviews.Live;

/// <summary>Identifies the account and destination before this PC selects private data.</summary>
public sealed record ReviewAccount(Guid WorkspaceId, string Owner);

/// <summary>Only the input fingerprint and execution metadata may cross the boundary at queue time.</summary>
public sealed record ScanManifest(Guid ScanId, Guid? ParentId, string Repository, string Branch, string Head,
    string Digest, string Model, int Agents, string PublicKey);

/// <summary>The sequence is a compare and swap token for the next progress change.</summary>
public sealed record ScanStep(int Sequence, string Phase, int Completed, string? ProjectionHash = null);

/// <summary>Discloses exactly the fields the reviewer previews.</summary>
public sealed record SharedReview(Guid WorkspaceId, string Owner, Guid ScanId, Guid FindingId, string Repository,
    string Branch, string Head, string Digest, string Title, string Impact, string Location, string Investigator,
    string Verifier, DateTimeOffset VerifiedAt, string ProofHash);

/// <summary>The supervisor signs the approved projection on the PC that holds the evidence.</summary>
public sealed record Approval(SharedReview Finding, string Signature);

/// <summary>A durable receipt allows a retry after the first response was lost.</summary>
public sealed record ReviewReceipt(Guid ScanId, string Owner, DateTimeOffset At, ScanStep Step);

/// <summary>Only the approved original and the latest attested lifecycle facts may cross the device boundary.</summary>
public sealed record FindingUpdate(SharedReview Finding, Guid FlagId, string Revision, int Version, string State,
    string Head, string Branch, string Model, string Level, DateTimeOffset CheckedAt, string CheckHash, string Verdict)
{
    /// <summary>The reviewer approves the place with the update. It is sent beside the update, never inside it.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FindingPlace? Place { get; init; }
}

/// <summary>Bind the lifecycle and version to the enrolled signing device.</summary>
/// <remarks>The first signature covers the update alone, so a host that does not know a place still verifies it.</remarks>
public sealed record SignedUpdate(FindingUpdate Update, string Signature)
{
    /// <summary>Where the finding stands at the head of the update. It is left out when it is not known.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FindingPlace? Place { get; init; }

    /// <summary>Binds the place to this update. It covers the update with the place as its last member.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PlaceSignature { get; init; }
}

/// <summary>Record server time and the authenticated name independently of client-provided text.</summary>
public sealed record FindingReceipt(FindingUpdate Update, DateTimeOffset At, string? Author);

/// <summary>One row per finding, independent of the age and size of its evidence history.</summary>
public sealed record WorkspaceFindingSummary(Guid ScanId, Guid FindingId, string Title, string Location, string State,
    DateTimeOffset PublishedAt, DateTimeOffset UpdatedAt, string? Author);

/// <summary>A continuation retains the original cutoff while the user moves through the list.</summary>
public sealed record WorkspaceFindingPage(WorkspaceFindingSummary[] Items, string? Next);

/// <summary>The server receipt and verification facts do not repeat the immutable finding text.</summary>
public sealed record WorkspaceFindingAudit(int Version, Guid FlagId, string Revision, string State, string Head, string Branch,
    string Model, string Level, DateTimeOffset CheckedAt, string CheckHash, string Verdict, DateTimeOffset At, string? Author);

/// <summary>The immutable original is sent once. Earlier receipts can be requested by version.</summary>
public sealed record WorkspaceFindingDetail(SharedReview Finding, DateTimeOffset PublishedAt, WorkspaceFindingAudit[] History, int? Before);

/// <summary>A source is pinned by identity, revision and the exact text that the reviewer approved for analysis.</summary>
public sealed record ContextPin(string Source, string Key, string Revision, string Title, string Text);

/// <summary>Both investigators and a fresh verifier receive the same frozen rule and exceptions.</summary>
public sealed record ReviewIntent(string Question, string[] Checks, string[] Files, ContextPin[] Context);

/// <summary>The provider's response ID and resolved model distinguish independent calls.</summary>
public sealed record Observation(string ResponseId, string Model, DateTimeOffset Started, DateTimeOffset Finished,
    string Verdict, string Title, string Impact, string File, int Line, string Evidence, string Control)
{
    /// <summary>The investigator freezes the allegation before independent inspection.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BehaviorClaim? Claim { get; init; }

    /// <summary>The verifier returns observations for both frozen cases.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BehaviorCheck? Check { get; init; }
}

/// <summary>A failed cleanliness check never produces a VerificationRun.</summary>
public sealed record VerificationRun(Guid FlagId, string Branch, string Head, string Tree, string InputHash, Observation Result)
{
    /// <summary>Pin an attempt even when two checks use the same head.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReviewRequest? Request { get; init; }

    /// <summary>Only a local executable check can supply these values.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BehaviorCheck? Measured { get; init; }

    /// <summary>Evidence must identify the runtime as well as the model.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Provider { get; init; }

    /// <summary>Keep policy changes attributable.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Policy { get; init; }

    /// <summary>Every resolution reuses the original intent.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? IntentDigest { get; init; }

    /// <summary>Read from the checked commit. Earlier proofs and a location that the commit does not hold have none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FindingPlace? Place { get; init; }
}

/// <summary>Retain the platform clock for phases with no agent response, including cancellations.</summary>
public sealed record ScanTiming(DateTimeOffset? Running = null, DateTimeOffset? Verifying = null, DateTimeOffset? Ended = null);

/// <summary>The brief and repository mapping belong to a single workspace on this PC.</summary>
public sealed record ReviewScan(Guid LocalWorkspace, Guid RepositoryId, ReviewAccount Account, ScanManifest Manifest,
    ReviewIntent Intent, DateTimeOffset QueuedAt, ScanStep Step, Observation?[] Assignments, VerificationRun? Verification = null,
    SharedReview? Finding = null, DateTimeOffset? PublishedAt = null, string? Notice = null)
{
    /// <summary>Only the local journal needs these timestamps to replay the monitor across MCP processes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ScanTiming? Timing { get; init; }

    /// <summary>A Flag is the immutable first assertion of one investigator.</summary>
    public Guid FlagId(int index) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{Manifest.ScanId:D}/{index}")).AsSpan(0, 16));

    /// <summary>Historical single-proof receipts stay readable and cannot authorize new checks.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FlagReview[]? Tracks { get; init; }

    /// <summary>Only a complete investigation can open a private verification queue.</summary>
    public ReviewScan FinishInvestigation() => this with
    {
        Tracks = [.. Assignments.Select((item, index) => (item, index)).Where(x => x.item?.Verdict == "flag")
            .Select(x => FlagReview.Create(this, x.index))]
    };

    /// <summary>The journal rejects concurrent writers on the same scan sequence.</summary>
    public ReviewScan Record(FlagReview track) => this with
    {
        Tracks = [.. Tracks!.Select(x => x.FlagId == track.FlagId ? track : x)],
        Step = Step with { Sequence = Step.Sequence + 1 }
    };

    /// <summary>Stable web JSON binds the approved values to the server's receipt.</summary>
    public static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web)));
}
