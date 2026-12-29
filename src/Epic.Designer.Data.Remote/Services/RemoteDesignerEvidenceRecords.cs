using System.Globalization;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The assessments that the host keeps: read by route, recorded by typed request.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
/// <param name="requests">Sends the typed requests.</param>
internal sealed class RemoteDesignerEvidenceRecords(DesignerHost host, DesignerHostRequests requests) : IDesignerEvidenceRecords
{
    /// <inheritdoc />
    /// <remarks>
    /// The ID of the update is the request ID. The author is not sent: the host records the person it signed in.
    /// </remarks>
    public async Task<ImplementationUpdateDetail> RecordAsync(CompleteImplementationUpdate update, string? author, CancellationToken cancellationToken)
    {
        RecordImplementationUpdate request = update.Update;
        var input = new RecordImplementationUpdateInput(request.StepId.ToString("D"), request.RequirementId,
            request.GitRepositorySourceId.ToString("D"), request.RefName, request.ScannedHeadCommit,
            update.ScannedAtUtc.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture),
            request.ExpectedRequirementVersion, request.ExpectedStepVersion, request.Assessment, request.Summary,
            [.. request.Locations.Zip(update.Code, (location, code) => new RecordedCodeInput(location.RelativePath, location.StartLine,
                location.EndLine, location.Explanation, code.LastChangedCommit, location.ArchiveEntryPath, code.Excerpt))],
            request.ExpectedLatestUpdateId?.ToString("D"), request.Gaps);
        _ = await requests.SendAsync(RecordImplementationUpdateRequest.TypeName,
            DesignerAddress.OfScenario(request.WorkspaceId, update.DomainId, update.ScenarioId), input, cancellationToken, request.UpdateId)
            .ConfigureAwait(false);
        return await DesignerReadBack.AfterAsync("The host recorded the assessment",
            () => ReadUpdateAsync(request.WorkspaceId, request.UpdateId, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<ImplementationUpdateDetail> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken) =>
        host.ReadEvidenceAsync<ImplementationUpdateDetail>(DesignerHostPaths.Update(workspaceId, updateId), cancellationToken);

    /// <inheritdoc />
    public async Task<int> RedactAsync(Guid workspaceId, Guid updateId, int? location, CancellationToken cancellationToken) =>
        (await requests.SendAsync(RedactImplementationUpdateRequest.TypeName, DesignerAddress.OfUpdate(workspaceId, updateId),
            new RedactImplementationUpdateInput(location), cancellationToken).ConfigureAwait(false)).Effects.Count == 0 ? 0 : 1;

    /// <inheritdoc />
    public Task<ImplementationHistory> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        int? beforeSequence, CancellationToken cancellationToken)
    {
        List<KeyValuePair<string, string>> query = [new("sourceId", sourceId.ToString("D")), new("ref", refName ?? "")];
        if (beforeSequence is { } before)
        {
            query.Add(new("before", before.ToString(CultureInfo.InvariantCulture)));
        }

        return host.ReadEvidenceAsync<ImplementationHistory>(DesignerHostPaths.History(workspaceId, stepId, requirementId), query, cancellationToken);
    }
}
