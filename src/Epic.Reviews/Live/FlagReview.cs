using Epic.Reviews.Contracts;

namespace Epic.Reviews.Live;

/// <summary>A portable claim separates the rule and both probes from the investigator's proposed explanation.</summary>
public sealed record BehaviorClaim(string Trigger, string Expected, string Observed, string ControlCase, string ControlExpected, string Falsifier)
{
    /// <summary>An ambiguous observation cannot become a testable flag.</summary>
    public bool Complete() => new[] { Trigger, Expected, Observed, ControlCase, ControlExpected, Falsifier }
        .All(s => !string.IsNullOrWhiteSpace(s) && s.Length <= 800 && !s.Any(char.IsControl)) &&
        !Same(Trigger, ControlCase) && !Same(Observed, Expected);

    /// <summary>Unknown outcomes remain inconclusive. The verifier never authorizes a finding by label alone.</summary>
    internal string Evaluate(BehaviorCheck check) =>
        !Same(check.Trigger, Trigger) || !Same(check.ControlCase, ControlCase) || !Same(check.ControlActual, ControlExpected)
            ? "inconclusive" : Same(check.Actual, Observed) ? "confirmed" : Same(check.Actual, Expected) ? "refuted" : "inconclusive";

    private static bool Same(string? left, string right) => string.Equals(left?.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Both cases must be observed independently, including the permitted behavior.</summary>
public sealed record BehaviorCheck(string Trigger, string Actual, string ControlCase, string ControlActual);

/// <summary>Each request fences retries, stale buttons, cancellation and evidence from another revision.</summary>
public sealed record ReviewRequest(Guid Id, string Revision, bool Resolution, DateTimeOffset Started, string Actor,
    string Model, string Branch, string Head, string Tree, string InputHash);

/// <summary>Only successful execution has a proof. Refusals, stops and human decisions retain their own audit events.</summary>
public sealed record ReviewAction(ReviewRequest Request, string Outcome, DateTimeOffset At, string State,
    string? Reason = null, VerificationRun? Proof = null);

/// <summary>Independent flag history. Publication never changes the original assertion or its first confirmation.</summary>
public sealed record FlagReview(Guid FlagId, int Index, string Revision, string State, ReviewAction[] History,
    ReviewRequest? Pending = null, SharedReview? Finding = null, DateTimeOffset? PublishedAt = null, int SharedVersion = 0, int SharedThrough = 0)
{
    /// <summary>Explicit approval covers the exact next version. Notes and raw observations never leave the device.</summary>
    public FindingUpdate? Preview
    {
        get
        {
            if (Finding == null || Pending != null || History.Length == SharedThrough)
            {
                return null;
            }

            ReviewAction? last = History.LastOrDefault(a => a.Proof != null && (a.Outcome is "confirmed" or "refuted"));
            if (last?.Proof == null || (PublishedAt != null && !History.Skip(SharedThrough)
                .Any(a => a.Outcome is "Decision" or "confirmed" or "refuted")))
            {
                return null;
            }

            return new(Finding, FlagId, Revision, SharedVersion + 1, State, last.Request.Head, last.Request.Branch,
                last.Proof.Result.Model, last.Proof.Measured == null ? "Corroborated" : "Reproduced",
                last.Proof.Result.Finished, ReviewScan.Hash(last.Proof), last.Outcome)
            {
                Place = last.Proof.Place
            };
        }
    }

    /// <summary>Refresh the approval if the proof or state changes.</summary>
    public string? ApprovalDigest => Preview is { } preview ? ReviewScan.Hash(preview) : null;

    /// <summary>Bind the observation to the exact frozen intent and target.</summary>
    public static FlagReview Create(ReviewScan scan, int index) =>
        new(scan.FlagId(index), index, ReviewScan.Hash(new { scan.Manifest.Digest, Claim = scan.Assignments[index] }), "Pending", []);

    /// <summary>A retry may never change the request or pay for another turn.</summary>
    public bool Seen(Guid id) => Pending?.Id == id || History.Any(a => a.Request.Id == id);

    /// <summary>Only the original owner may request a check against this immutable flag.</summary>
    public FlagReview Begin(ReviewScan scan, ReviewRequest request)
    {
        if (Pending != null || request.Id == Guid.Empty || Seen(request.Id) || request.Actor != scan.Account.Owner ||
            request.Revision != Revision || scan.Step.Phase != "Completed" || this.Revision != Create(scan, Index).Revision ||
            request.Resolution != (Finding != null) || State is "Refuted" or "Dismissed" ||
            scan.Assignments[Index] is not { Verdict: "flag", Claim: { } rule } || !rule.Complete())
        {
            throw new ReviewValidationException("Refresh the flag before requesting another independent check.");
        }

        return this with { Pending = request };
    }

    /// <summary>Rejected or abandoned requests can be inspected but cannot look like verification.</summary>
    public FlagReview Refuse(string reason, bool stopped = false) =>
        Finish(new(Pending!, stopped ? "Stopped" : "Refused", DateTimeOffset.UtcNow, State, reason));

    /// <summary>The supervisor derives the outcome from the independent observation and the frozen cases.</summary>
    public FlagReview Complete(ReviewScan scan, Observation answer, BehaviorCheck? measured, string provider, FindingPlace? place)
    {
        ReviewRequest request = Pending ?? throw new ReviewValidationException("No active verification request.");
        Observation flag = scan.Assignments[Index]!;
        if (answer.Check is not { } check || string.IsNullOrWhiteSpace(answer.Model) || string.IsNullOrWhiteSpace(answer.ResponseId) ||
            scan.Assignments.Any(x => x == null || x.ResponseId == answer.ResponseId) ||
            scan.Tracks!.SelectMany(t => t.History).Any(a => a.Proof?.Result.ResponseId == answer.ResponseId) ||
            answer.Started < request.Started || answer.Finished < answer.Started || string.IsNullOrWhiteSpace(request.InputHash) ||
            string.IsNullOrWhiteSpace(request.Tree) || string.IsNullOrWhiteSpace(request.Branch) ||
            (!request.Resolution && (request.Head != scan.Manifest.Head || request.Branch != scan.Manifest.Branch)) ||
            (request.Resolution && request.Head == (History.LastOrDefault(a => a.Proof != null && a.Outcome != "inconclusive")?.Request.Head ?? scan.Manifest.Head)))
        {
            throw new ReviewValidationException("The response is not a fresh independent check of this target.");
        }

        string outcome = flag.Claim!.Evaluate(check);
        if (answer.Verdict == "inconclusive" || string.IsNullOrWhiteSpace(answer.Control) || string.IsNullOrWhiteSpace(answer.Evidence) ||
            answer.Evidence == answer.Control || answer.File != flag.File || (!request.Resolution && answer.Line != flag.Line) ||
            (measured != null && flag.Claim.Evaluate(measured) != outcome) ||
            (request.Resolution && History.Any(a => a.Proof?.Measured != null) && measured == null))
        {
            outcome = "inconclusive";
        }

        var proof = new VerificationRun(FlagId, request.Branch, request.Head, request.Tree, request.InputHash, answer with { Verdict = outcome })
        {
            Request = request,
            Provider = provider,
            Measured = measured,
            Policy = "behavior-v1",
            IntentDigest = scan.Manifest.Digest,
            Place = place
        };
        string state = (request.Resolution, outcome) switch
        {
            (false, "confirmed") => "Open",
            (false, "refuted") => "Refuted",
            (false, _) => "Inconclusive",
            (true, "refuted") => "Resolved",
            (true, "confirmed") => "Reopened",
            _ => State
        };
        SharedReview? finding = Finding;
        if (!request.Resolution && outcome == "confirmed")
        {
            finding = new(scan.Account.WorkspaceId, scan.Account.Owner, scan.Manifest.ScanId, Guid.NewGuid(), scan.Manifest.Repository,
                scan.Manifest.Branch, scan.Manifest.Head, scan.Manifest.Digest, flag.Title, flag.Impact, $"{flag.File}:{flag.Line}",
                flag.Model, answer.Model, answer.Finished, ReviewScan.Hash(new { flag, proof }));
        }

        return Finish(new(request, outcome, DateTimeOffset.UtcNow, state, Proof: proof)) with { Finding = finding };
    }

    /// <summary>Human triage can never confirm a flag or mark a fix verified.</summary>
    public FlagReview Decide(ReviewRequest request, string state, string? reason)
    {
        bool valid = (State, state) switch
        {
            ("Open" or "Reopened", "InProgress") or ("Open" or "InProgress" or "Reopened", "FixProposed") => true,
            ("Open" or "InProgress" or "FixProposed" or "Reopened", "Dismissed") =>
                !string.IsNullOrWhiteSpace(reason) && reason.Length <= 500,
            _ => false
        };
        if (Pending != null || Finding == null || !valid || request.Revision != Revision)
        {
            throw new ReviewValidationException("Invalid decision. A dismissal requires a reason.");
        }

        return Finish(new(request, "Decision", DateTimeOffset.UtcNow, state, reason?.Trim()));
    }

    private FlagReview Finish(ReviewAction action) =>
        this with { Pending = null, History = [.. History, action], State = action.State };
}
