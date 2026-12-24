using System.Globalization;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.record_implementation_update</c>: appends a complete assessment that a PC checked at the
/// provider.
/// </summary>
/// <remarks>
/// The request ID is the ID of the assessment. The input has no preview ID: a preview exists on the PC that made it only.
/// The author is the person the host signed in, and the input has no field for one.
/// </remarks>
public sealed class RecordImplementationUpdateRequest()
    : DesignerEvidenceRequestType<DesignerScenarioTarget, RecordImplementationUpdateInput>(TypeName, "scenario")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".record_implementation_update";

    /// <inheritdoc/>
    protected override DesignerScenarioTarget? ReadTarget(string address) => DesignerAddress.ReadScenario(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerScenarioTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfScenario(target.WorkspaceId, target.DomainId, target.ScenarioId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerScenarioTarget, RecordImplementationUpdateInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        RecordImplementationUpdateInput input = request.Input;
        Guid? sourceId = null;
        Guid? latest = null;
        DateTimeOffset scannedAt = default;
        if ((ReadId(input.StepId, "stepId", out Guid? stepId) ?? ReadId(input.SourceId, "sourceId", out sourceId)
            ?? ReadId(input.ExpectedLatestUpdateId, "expectedLatestUpdateId", out latest) ?? ReadTime(input.ScannedAtUtc, out scannedAt)) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        string? author = services.Author is { } person ? person.PersonBehind(request.Entry.Origin) : request.Entry.Origin.Asker;
        if (string.IsNullOrWhiteSpace(author))
        {
            return ValueTask.FromResult<RequestResult>(new RequestResult.Refused(RequestCode.NotAllowed,
                "An assessment names who recorded it, and nobody is signed in."));
        }

        IDesignerEvidenceRecords evidence = Registered(services.Evidence);
        DesignerScenarioTarget target = request.Target;
        var update = new CompleteImplementationUpdate(target.DomainId, target.ScenarioId,
            new(target.WorkspaceId, stepId!.Value, input.RequirementId, sourceId!.Value, input.RefName, input.ScannedHeadCommit,
                input.ExpectedRequirementVersion, input.ExpectedStepVersion, latest, request.RequestId, input.Assessment, input.Summary, input.Gaps,
                [.. input.Locations.Select(location => new CodeLocationInput(location.RelativePath, location.StartLine, location.EndLine,
                    location.Explanation, location.ArchiveEntryPath))]),
            scannedAt, [.. input.Locations.Select(location => new CapturedCode(location.LastChangedCommit, location.Excerpt))]);
        return RecordAsync(services, request, target.WorkspaceId, token => evidence.RecordAsync(update, author, token),
            saved => new RequestMade([Created(DesignerAddress.OfUpdate(target.WorkspaceId, saved.Update.Id), saved.Update.Sequence)],
                $"Assessment {saved.Update.Assessment} of requirement {saved.Update.RequirementId} recorded."),
            cancellationToken, new DesignerRefusalContext(false, null, $"{RequestEnvelope.Names.Input}.stepId"));
    }

    private static RequestResult.Refused? ReadTime(string text, out DateTimeOffset time) =>
        DateTimeOffset.TryParseExact(text, ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ssK"], CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out time)
            ? null
            : DesignerRefusals.InvalidInput($"{RequestEnvelope.Names.Input}.scannedAtUtc", "The time must be in ISO 8601 form.",
                "Send the time in UTC, such as 2026-01-31T09:30:00Z.");
}
