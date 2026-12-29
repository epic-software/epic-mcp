using System.Collections.Concurrent;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Live;

namespace Epic.Modules.Reviews.Live;

/// <summary>A versioned reference avoids accepting arbitrary source text from the browser.</summary>
internal sealed record SourceChoice(string Source, string Key, string Revision);

/// <summary>All writes apply to a specific scan or preview. A rerun gets a new identity.</summary>
internal sealed record LiveCommand(string Action, Guid? ScanId = null, Guid? ParentId = null, Guid? RepositoryId = null,
    string? Question = null, string[]? Checks = null, string[]? Files = null, SourceChoice[]? Context = null,
    string? Source = null, string? Digest = null, Guid? FlagId = null, Guid? RequestId = null, string? Revision = null,
    string? Decision = null, string? Reason = null, int? Version = null, string? Head = null, string? Branch = null,
    string? Cursor = null, Guid? FindingId = null, int? Before = null);

/// <summary>Provides only a registered identifier and friendly name to the browser.</summary>
internal sealed record CheckoutChoice(Guid Id, string Name);

/// <summary>The app shows this immutable target and the exact brief before asking for consent.</summary>
internal sealed record PreparedScan(ScanManifest Manifest, ReviewIntent Intent, string Fingerprint);

/// <summary>Allow review of the proposed target before committing any model usage.</summary>
internal sealed record ReviewTarget(string Branch, string Head);

/// <summary>Live state comes from private checkpoints and the separately authorized workspace list.</summary>
internal sealed record LiveResult(ReviewAccount Account, CheckoutChoice[] Repositories, string Model, bool Available,
    ReviewScan[]? Scans = null, ContextPin[]? Sources = null, PreparedScan? Preview = null, WorkspaceFindingSummary[]? Shared = null)
{
    /// <summary>Only the list operation returns an opaque continuation.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Next { get; init; }

    /// <summary>Read the approved evidence only after the user selects a finding.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorkspaceFindingDetail? Detail { get; init; }

    /// <summary>No working copy contents are sent in the target preview.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReviewTarget? Target { get; init; }

    /// <summary>Source is returned only to an explicit local read. The signed projection stays unchanged.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReviewExcerpt? Excerpt { get; init; }
}

/// <summary>One initiating PC owns execution. The connected service owns queue acceptance and promotion receipts.</summary>
internal sealed partial class LiveReviews(ReviewHost host, ReviewDevice device, ReviewSources sources, ReviewCheckout checkout,
    ScanJournal journal, ReviewAgent agent)
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _active = new();

    /// <summary>All operations start with a fresh signed-in account and stay bound to it.</summary>
    internal async Task<LiveResult> ExecuteAsync(Guid workspace, LiveCommand request, CancellationToken token)
    {
        using var signIn = SignInScope.Begin();
        ReviewAccount account = await host.AccountAsync(token);
        string scope = host.Scope(account, workspace);
        var result = new LiveResult(account, [.. checkout.Choices(workspace).Select(x => new CheckoutChoice(x.RepositoryId, x.RepositoryName))],
            agent.Model, agent.Available);
        Guid id = request.ScanId ?? Guid.Empty;
        ReviewScan Current(Guid key) => journal.Read(scope, key).SingleOrDefault()
            ?? throw new ReviewValidationException("This scan is not available in the selected workspace.");
        LiveResult Read() => result with { Scans = journal.Read(scope) };
        switch (request.Action)
        {
            case "read":
                return Read();
            case "shared":
                WorkspaceFindingPage page = await host.SharedAsync(account, request.Cursor, token);
                return result with { Shared = page.Items, Next = page.Next };
            case "detail" when request.FindingId is Guid findingId:
                return result with { Detail = await host.DetailAsync(account, id, findingId, request.Before, token) };
            case "excerpt":
                ReviewScan? local = journal.Read(scope, id).SingleOrDefault();
                SharedReview? recorded = local?.Tracks?.FirstOrDefault(t => t.Finding?.ProofHash == request.Digest)?.Finding ??
                    local?.Finding;
                if (recorded == null && request.FindingId is Guid selected)
                {
                    recorded = (await host.DetailAsync(account, id, selected, null, token)).Finding;
                }
                if (recorded == null || recorded.WorkspaceId != account.WorkspaceId || recorded.ProofHash != request.Digest)
                {
                    throw new ReviewValidationException("The selected finding is no longer available.");
                }

                return result with { Excerpt = await checkout.ExcerptAsync(workspace, recorded, token) };
            case "sources":
                return result with { Sources = await sources.ResolveAsync(request.Source!, workspace, account.WorkspaceId, token) };
            case "preview" or "queue":
                if (request.ParentId is Guid parent && Current(parent).RepositoryId != request.RepositoryId)
                {
                    throw new ReviewValidationException("A rerun belongs to the same repository.");
                }

                (PreparedScan preview, SourceTree source) = await PrepareAsync(workspace, account, request, token);
                if (request.Action == "preview")
                {
                    return result with { Preview = preview };
                }

                if (!agent.Available || request.Digest != preview.Manifest.Digest)
                {
                    throw new ReviewValidationException("The preview changed or the model is unavailable. Check setup and preview again.");
                }

                if (journal.Read(scope, id).Length > 0)
                {
                    if (Current(id).Manifest != preview.Manifest)
                    {
                        throw new ReviewValidationException("A queued scan is immutable. Use Re-run to change the brief.");
                    }

                    return Read();
                }

                ReviewReceipt queued = await host.WriteAsync(account, id, "", preview.Manifest, token);
                var scan = new ReviewScan(workspace, request.RepositoryId!.Value, account, preview.Manifest, preview.Intent,
                    queued.At, queued.Step, new Observation?[preview.Manifest.Agents]);
                var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(12));
                if (_active.TryAdd(id, cancellation))
                {
                    try
                    {
                        journal.Append(scope, scan);
                        _ = Task.Run(() => RunAsync(scope, scan, source, cancellation), CancellationToken.None);
                    }
                    catch
                    {
                        Release(id, cancellation);
                        throw;
                    }
                }
                else
                {
                    cancellation.Dispose();
                }

                return Read();
            case "stop":
                ReviewScan stopped = Current(id);
                if (_active.TryGetValue(id, out CancellationTokenSource? active))
                {
                    await active.CancelAsync();
                }
                else if (stopped.Step.Phase is "Queued" or "Running" or "Investigating" or "Verifying")
                {
                    await AdvanceAsync(scope, stopped, "Stopped", token);
                }

                return Read();
            case "target":
                ReviewScan original = Current(id);
                SourceTree candidate = await checkout.CaptureAsync(workspace, original.RepositoryId, original.Intent.Files, token);
                if (candidate.Repository != original.Manifest.Repository)
                {
                    throw new ReviewValidationException("The repository binding changed.");
                }

                return result with { Target = new(candidate.Branch, candidate.Head) };
            case "verify" or "resolve" or "decide" or "cancelCheck" or "share":
                await ApplyFlagAsync(scope, Current(id), request, token);
                return Read();
            case "publish":
                ReviewScan confirmed = Current(id);
                if (confirmed.PublishedAt is null)
                {
                    Approval approval = device.Sign(confirmed, request.Digest);
                    ReviewReceipt receipt = await host.WriteAsync(account, id, "findings", approval, token);
                    journal.Append(scope, confirmed with { PublishedAt = receipt.At, Step = receipt.Step });
                }

                return Read();
            default:
                throw new ReviewValidationException("Unknown Live review command.");
        }
    }

    private async Task<(PreparedScan, SourceTree)> PrepareAsync(Guid workspace, ReviewAccount account, LiveCommand command, CancellationToken token)
    {
        if (command.ScanId is not Guid id || id == Guid.Empty || command.RepositoryId is not Guid repo ||
            string.IsNullOrWhiteSpace(command.Question) || command.Question.Length > 3000 ||
            command.Checks is not { Length: 1 or 2 } checks || checks.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 1000) ||
            checks.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != checks.Length ||
            command.Context is { Length: > 12 })
        {
            throw new ReviewValidationException("Choose a repository, state the rule and assign one or two distinct checks.");
        }

        SourceTree source = await checkout.CaptureAsync(workspace, repo, command.Files ?? [], token);
        List<ContextPin> pins = [];
        foreach (IGrouping<string, SourceChoice> group in (command.Context ?? []).GroupBy(x => x.Source))
        {
            ContextPin[] options = await sources.ResolveAsync(group.Key, workspace, account.WorkspaceId, token, [.. group.Select(x => x.Key)]);
            foreach (SourceChoice choice in group)
            {
                pins.Add(options.SingleOrDefault(p => p.Key == choice.Key && p.Revision == choice.Revision)
                    ?? throw new ReviewValidationException("A selected source changed. Select the current revision and preview it again."));
            }
        }

        if (pins.Sum(x => x.Text.Length) > 32000)
        {
            throw new ReviewValidationException("Keep context within 32,000 characters for this scan.");
        }

        var intent = new ReviewIntent(command.Question.Trim(), checks, command.Files!, [.. pins]);
        string digest = ReviewScan.Hash(new
        {
            workspace,
            account,
            repo,
            id,
            command.ParentId,
            source.Repository,
            source.Branch,
            source.Head,
            source.Tree,
            intent,
            agent.Model,
            device.PublicKey
        });
        var manifest = new ScanManifest(id, command.ParentId, source.Repository, source.Branch, source.Head, digest, agent.Model, checks.Length, device.PublicKey);
        return (new(manifest, intent, device.Fingerprint), source);
    }

    private async Task RunAsync(string scope, ReviewScan scan, SourceTree source, CancellationTokenSource lifetime)
    {
        CancellationToken token = lifetime.Token;
        List<Task<(int Index, Observation Result)>> pending = [];
        try
        {
            scan = await AdvanceAsync(scope, scan, "Running", token);
            await RequireSameAsync(scan, source, token);
            pending.AddRange(scan.Intent.Checks.Select(async (check, index) =>
                (index, await agent.RunAsync(scan.Intent, source, check, null, token))));
            while (pending.Count > 0)
            {
                Task<(int Index, Observation Result)> ready = await Task.WhenAny(pending);
                pending.Remove(ready);
                (int index, Observation observation) = await ready;
                token.ThrowIfCancellationRequested();
                Observation?[] completed = [.. scan.Assignments];
                completed[index] = observation;
                scan = await AdvanceAsync(scope, scan with { Assignments = completed }, "Investigating", token, index);
            }

            token.ThrowIfCancellationRequested();
            await AdvanceAsync(scope, scan.FinishInvestigation(), "Completed", token);
        }
        catch (Exception error)
        {
            bool cancelled = token.IsCancellationRequested;
            string message = error is ReviewValidationException ? error.Message :
                cancelled ? "Execution stopped or timed out." : "Execution interrupted. Check the provider and host, then rerun.";
            ReviewScan latest = journal.Read(scope, scan.Manifest.ScanId).Single();
            try
            {
                await AdvanceAsync(scope, latest with { Notice = message }, cancelled ? "Stopped" : "Failed", CancellationToken.None);
            }
            catch (Exception)
            {
                journal.Append(scope, latest with
                {
                    Step = new(latest.Step.Sequence + 1, "Failed", latest.Step.Completed),
                    Timing = (latest.Timing ?? new ScanTiming()) with { Ended = DateTimeOffset.UtcNow },
                    Notice = message + " The host could not acknowledge the final state."
                });
            }
        }
        finally
        {
            await lifetime.CancelAsync();
            await ((Task)Task.WhenAll(pending)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Release(scan.Manifest.ScanId, lifetime);
        }
    }

    private async Task RequireSameAsync(ReviewScan scan, SourceTree source, CancellationToken token)
    {
        SourceTree current = await checkout.CaptureAsync(scan.LocalWorkspace, scan.RepositoryId, scan.Intent.Files, token);
        if (current.Head != source.Head || current.Branch != source.Branch || current.Tree != source.Tree || current.Repository != source.Repository)
        {
            throw new ReviewValidationException("The checkout changed. No verification was recorded.");
        }
    }

    private async Task<ReviewScan> AdvanceAsync(string scope, ReviewScan scan, string phase, CancellationToken token, int? assignment = null)
    {
        var step = new ScanStep(scan.Step.Sequence + 1, phase, scan.Assignments.Count(a => a != null),
            scan.Finding == null ? null : ReviewScan.Hash(scan.Finding));
        ReviewReceipt receipt = await host.WriteAsync(scan.Account, scan.Manifest.ScanId, "progress", step, token);
        ScanTiming timing = scan.Timing ?? new ScanTiming();
        ReviewScan next = scan with
        {
            Step = step,
            Timing = phase switch
            {
                "Running" => timing with { Running = receipt.At },
                "Verifying" => timing with { Verifying = receipt.At },
                "Completed" or "Failed" or "Stopped" => timing with { Ended = receipt.At },
                _ => timing
            }
        };
        journal.Append(scope, next, assignment);
        return next;
    }

    private void Release(Guid id, CancellationTokenSource cancellation)
    {
        _active.TryRemove(id, out _);
        cancellation.Dispose();
    }
}
