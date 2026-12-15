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

/// <summary>The workspace sees only the approved projection and its server timestamp.</summary>
public sealed record PublishedReview(SharedReview Finding, DateTimeOffset PublishedAt);

/// <summary>A source is pinned by identity, revision and the exact text that the reviewer approved for analysis.</summary>
public sealed record ContextPin(string Source, string Key, string Revision, string Title, string Text);

/// <summary>Both investigators and a fresh verifier receive the same frozen rule and exceptions.</summary>
public sealed record ReviewIntent(string Question, string[] Checks, string[] Files, ContextPin[] Context);

/// <summary>The provider's response ID and resolved model distinguish independent calls.</summary>
public sealed record Observation(string ResponseId, string Model, DateTimeOffset Started, DateTimeOffset Finished,
    string Verdict, string Title, string Impact, string File, int Line, string Evidence, string Control);

/// <summary>A failed cleanliness check never produces a VerificationRun.</summary>
public sealed record VerificationRun(Guid FlagId, string Branch, string Head, string Tree, string InputHash, Observation Result);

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

    /// <summary>Prevents an incomplete or self-confirmed claim from entering the promotion path.</summary>
    public ReviewScan Verify(VerificationRun run)
    {
        int position = Array.FindIndex(Assignments, a => a?.Verdict == "flag");
        Observation result = run.Result;
        if (Step.Phase != "Verifying" || Verification != null || position < 0 || run.FlagId != FlagId(position) ||
            run.Head != Manifest.Head || run.Branch != Manifest.Branch || string.IsNullOrWhiteSpace(run.Tree) ||
            string.IsNullOrWhiteSpace(result.ResponseId) || string.IsNullOrWhiteSpace(result.Model) ||
            Assignments.Any(a => a == null || a.ResponseId == result.ResponseId) ||
            result.Verdict is not ("confirmed" or "refuted" or "inconclusive"))
        {
            throw new InvalidOperationException("The proof does not match the scan.");
        }

        Observation claim = Assignments[position]!;
        if (result.Verdict != "confirmed")
        {
            return this with { Verification = run };
        }

        if (result.File != claim.File || result.Line != claim.Line || string.IsNullOrWhiteSpace(result.Control) ||
            string.IsNullOrWhiteSpace(result.Evidence) || result.Control == result.Evidence)
        {
            throw new InvalidOperationException("Confirmation needs the same location, independent evidence and a control.");
        }

        var finding = new SharedReview(Account.WorkspaceId, Account.Owner, Manifest.ScanId, Guid.NewGuid(), Manifest.Repository,
            Manifest.Branch, Manifest.Head, Manifest.Digest, claim.Title, claim.Impact, $"{claim.File}:{claim.Line}",
            claim.Model, result.Model, result.Finished, Hash(new { claim, run }));
        return this with { Verification = run, Finding = finding };
    }

    /// <summary>Stable web JSON binds the approved values to the server's receipt.</summary>
    public static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web)));
}
