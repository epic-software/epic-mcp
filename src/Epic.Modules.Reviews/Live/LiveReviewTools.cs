using System.ComponentModel;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp;
using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews.Live;

/// <summary>App visibility keeps model calls out of consent and promotion.</summary>
internal sealed partial class LiveReviewTools(LiveReviews live, ICapabilityAuthorization authorization)
{
    /// <summary>Reads the current owner's private state or an authorized source preview.</summary>
    /// <param name="workspaceId">The local workspace holding the checkout.</param>
    /// <param name="request">A read, shared, detail, excerpt, target, sources or preview command.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    [McpServerTool(Name = "reviews_live_read", Title = "Read Live review", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(LiveResult))]
    [Description("Reads private review scans, approved workspace findings, local committed excerpts, available sources or a resolved intent preview.")]
    public partial Task<CallToolResult> ReadAsync(Guid workspaceId, LiveCommand request, CancellationToken cancellationToken) =>
        InvokeAsync(workspaceId, request, false, cancellationToken);

    /// <summary>Only a reviewer in the app can accept the previewed input or projection.</summary>
    /// <param name="workspaceId">The local workspace holding the checkout.</param>
    /// <param name="request">A scan, flag verification, resolution, triage or approval command.</param>
    /// <param name="cancellationToken">Cancels the command before acceptance.</param>
    [McpServerTool(Name = "reviews_live_apply", Title = "Act on Live review", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(LiveResult))]
    [Description("Queues or stops work, verifies a flag or fix, records triage or approves a single workspace update.")]
    public partial Task<CallToolResult> ApplyAsync(Guid workspaceId, LiveCommand request, CancellationToken cancellationToken) =>
        InvokeAsync(workspaceId, request, true, cancellationToken);

    private Task<CallToolResult> InvokeAsync(Guid workspace, LiveCommand request, bool write, CancellationToken token)
    {
        List<string> actions = [WorkspaceActions.Read, ReviewsActions.Read];
        if (write)
        {
            actions.Add(WorkspaceActions.Write);
            actions.Add(request.Action is "publish" or "share" ? ReviewsActions.Publish : ReviewsActions.Register);
        }

        foreach (string? source in (request.Context ?? []).Select(x => x.Source).Append(request.Source).Distinct())
        {
            if (source is "Designer" or "Backlog" or "Index")
            {
                actions.Add(source.ToLowerInvariant() + ".read");
            }
        }

        return ReviewsToolPolicy.RunAsync<LiveResult>(authorization, actions, async () =>
        {
            if (write != (request.Action is "queue" or "stop" or "publish" or "verify" or "resolve" or "cancelCheck" or "decide" or "share"))
            {
                throw new ReviewValidationException("Use the matching Live review action.");
            }

            try
            {
                return await live.ExecuteAsync(workspace, request, token);
            }
            catch (HostSignInRequiredException error)
            {
                throw new ReviewValidationException(error.Message, error);
            }
            catch (HostUnavailableException error)
            {
                throw new ReviewValidationException("The connected service is unavailable. Check your sign-in and retry the same action.", error);
            }
        }, write);
    }
}
