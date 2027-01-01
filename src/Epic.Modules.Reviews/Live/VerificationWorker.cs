using Epic.Reviews.Contracts;
using Epic.Reviews.Live;

namespace Epic.Modules.Reviews.Live;

internal sealed partial class LiveReviews
{
    private async Task ApplyFlagAsync(string scope, ReviewScan scan, LiveCommand command, CancellationToken token)
    {
        Guid scanId = scan.Manifest.ScanId;
        FlagReview track = scan.Tracks?.SingleOrDefault(t => t.FlagId == command.FlagId && t.Revision == command.Revision)
            ?? throw new ReviewValidationException("Choose the current flag revision.");
        if (command.Action == "cancelCheck")
        {
            if (track.Pending != null && track.Pending.Id == command.RequestId)
            {
                // Commit the stop first. A concurrent completion has the same unique checkpoint number.
                FlagReview stopped = track.Refuse("Stopped by the reviewer.", true);
                journal.Append(scope, scan.Record(stopped), changed: stopped);
                if (_active.TryGetValue(scanId, out CancellationTokenSource? active))
                {
                    await active.CancelAsync();
                }
            }

            return;
        }

        if (command.RequestId is not Guid requestId || requestId == Guid.Empty)
        {
            throw new ReviewValidationException("A request identifier is required.");
        }

        // The journal reserves request IDs across the entire scan. Reject cross-flag reuse before a paid call.
        if (scan.Tracks!.Any(t => t.FlagId != track.FlagId && t.Seen(requestId)))
        {
            throw new ReviewValidationException("This request already belongs to a different flag.");
        }

        if (track.Seen(requestId) || (command.Action == "share" && track.PublishedAt != null && track.Preview == null))
        {
            return;
        }

        if (command.Version != scan.Step.Sequence || scan.Tracks!.Any(t => t.Pending != null) || _active.ContainsKey(scanId))
        {
            throw new ReviewValidationException("This scan changed or has an active check. Refresh it before continuing.");
        }

        if (command.Action == "share")
        {
            SignedUpdate signed = device.Approve(scan, track, command.Digest);
            FindingReceipt receipt = await host.ShareAsync(scan.Account, signed, token);
            journal.Append(scope, scan.Record(track with
            {
                PublishedAt = track.PublishedAt ?? receipt.At,
                SharedVersion = receipt.Update.Version,
                SharedThrough = track.History.Length
            }));
            return;
        }

        var request = new ReviewRequest(requestId, track.Revision, command.Action == "resolve", DateTimeOffset.UtcNow,
            scan.Account.Owner, agent.Model, scan.Manifest.Branch, scan.Manifest.Head, "", "");
        if (command.Action == "decide")
        {
            FlagReview decided = track.Decide(request, command.Decision ?? "", command.Reason);
            journal.Append(scope, scan.Record(decided), changed: decided);
            return;
        }

        FlagReview next = track.Begin(scan, request);
        var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(12));
        if (!_active.TryAdd(scanId, lifetime))
        {
            lifetime.Dispose();
            throw new ReviewValidationException("A verification is already running.");
        }

        try
        {
            ReviewScan running = scan.Record(next);
            journal.Append(scope, running);
            _ = Task.Run(() => VerifyAsync(scope, running, next, command.Head, command.Branch, lifetime), CancellationToken.None);
        }
        catch
        {
            Release(scanId, lifetime);
            throw;
        }
    }

    private async Task VerifyAsync(string scope, ReviewScan scan, FlagReview track, string? approvedHead, string? approvedBranch, CancellationTokenSource lifetime)
    {
        CancellationToken token = lifetime.Token;
        ReviewRequest request = track.Pending!;
        try
        {
            using ReviewIsolation isolation = checkout.Observe(scan.LocalWorkspace, scan.RepositoryId);
            SourceTree source = await checkout.CaptureAsync(scan.LocalWorkspace, scan.RepositoryId, scan.Intent.Files, token);
            request = request with { Head = source.Head, Tree = source.Tree, Branch = source.Branch, InputHash = ReviewScan.Hash(source.Files) };
            track = track with { Pending = request };
            if (source.Repository != scan.Manifest.Repository || scan.Manifest.PublicKey != device.PublicKey ||
                (!request.Resolution && (source.Head != scan.Manifest.Head || source.Branch != scan.Manifest.Branch)) ||
                (request.Resolution && (source.Head != approvedHead || source.Branch != approvedBranch || track.History.Any(a =>
                    a.Proof != null && (a.Outcome is "confirmed" or "refuted") && a.Request.Head == source.Head))))
            {
                throw new ReviewValidationException("Check the registered device, repository and commit. Resolution needs a new, approved commit.");
            }

            if (!agent.Available)
            {
                throw new ReviewValidationException("The independent verifier is unavailable.");
            }

            Observation flag = scan.Assignments[track.Index]!;
            isolation.RequireUnchanged();
            Observation answer = await agent.RunAsync(scan.Intent, source, scan.Intent.Checks[track.Index], flag, token);
            BehaviorCheck? measured = PredicateCheck.Measure(source, flag, answer.Line);
            await RequireSameAsync(scan, source, token);
            FindingPlace? place = await checkout.PlaceAsync(scan.LocalWorkspace, scan.RepositoryId, source.Head, answer.File, answer.Line, token);
            FlagReview completed = track.Complete(scan, answer, measured, agent.Provider, place);
            token.ThrowIfCancellationRequested();
            isolation.RequireUnchanged();
            journal.Append(scope, scan.Record(completed), changed: completed);
        }
        catch (Exception error)
        {
            bool cancelled = token.IsCancellationRequested;
            string reason = error is ReviewValidationException ? error.Message :
                cancelled ? "Verification stopped or timed out." : "The independent check failed. Review the input and try again.";
            FlagReview failed = track.Refuse(reason, cancelled);
            // Another process may have recorded the stop. Never replace that durable outcome.
            try
            {
                if (journal.Read(scope, scan.Manifest.ScanId).Single().Step.Sequence == scan.Step.Sequence)
                {
                    journal.Append(scope, scan.Record(failed), changed: failed);
                }
            }
            catch (ReviewValidationException) { }
        }
        finally
        {
            Release(scan.Manifest.ScanId, lifetime);
        }
    }
}
