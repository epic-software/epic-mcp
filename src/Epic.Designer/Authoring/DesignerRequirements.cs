using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Owns shared wording and its applicability to steps.
/// </summary>
public sealed class DesignerRequirements(IDesignerStore<IDesignerRequirementReader, IDesignerRequirementWriter> store,
    IWorkspaceCatalogQueryService catalog, TimeProvider clock) : IDesignerRequirements, IRequirementCatalogue
{
    /// <inheritdoc />
    public async Task<RequirementDetail[]> ListRequirementsAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await store.ReadAsync(workspaceId, async reader =>
            (await reader.RequirementsAsync(workspaceId, null, cancellationToken).ConfigureAwait(false)).Select(DesignerViews.Map).ToArray(),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RequirementDetail> SaveRequirementAsync(Guid workspaceId, string id, string description, string? expectedVersion,
        CancellationToken cancellationToken)
    {
        if (expectedVersion is not null)
        {
            return await EditRequirementAsync(new(workspaceId, id, description, expectedVersion), cancellationToken).ConfigureAwait(false);
        }

        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(workspaceId, async writer =>
        {
            var requirement = new Requirement(id, description);
            Requirement? retained = await writer.RequirementAsync(workspaceId, requirement.Id, cancellationToken).ConfigureAwait(false);
            if (retained is null)
            {
                await writer.SaveAsync(workspaceId, requirement, cancellationToken).ConfigureAwait(false);
            }
            else if (retained.Description != requirement.Description)
            {
                throw new DesignerConflictException("This requirement ID already has different wording.", DesignerConflictReason.DifferentWording);
            }

            return DesignerViews.Map(requirement);
        }, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<StepRequirementLinkReceipt> LinkRequirementAsync(LinkStepRequirement request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(request.WorkspaceId, async writer =>
        {
            ProcessStep step = await DesignerRules.GetStepAsync(writer, request.WorkspaceId, request.StepId, cancellationToken).ConfigureAwait(false);
            DesignerRules.RequireActive(step);
            string id = Requirement.NormalizeId(request.RequirementId);
            Requirement? requirement = await writer.RequirementAsync(request.WorkspaceId, id, cancellationToken).ConfigureAwait(false);
            if (requirement is null)
            {
                requirement = new(id, request.Description ?? "");
                await writer.SaveAsync(request.WorkspaceId, requirement, cancellationToken).ConfigureAwait(false);
            }
            else if (request.Description is not null && requirement.Description != new Requirement(id, request.Description).Description)
            {
                throw new DesignerConflictException("This requirement ID already has different wording.", DesignerConflictReason.DifferentWording);
            }

            var link = new StepRequirement(request.WorkspaceId, request.StepId, id, null);
            await writer.SaveAsync(link, cancellationToken).ConfigureAwait(false);
            return new StepRequirementLinkReceipt(link.StepId, DesignerViews.Map(requirement));
        }, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> UnlinkRequirementAsync(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        return await store.WriteAsync(workspaceId, async writer =>
        {
            if (await writer.LinkAsync(workspaceId, stepId, id, cancellationToken).ConfigureAwait(false) is not { UnlinkedAtUtc: null } link)
            {
                return false;
            }

            await writer.SaveAsync(link with { UnlinkedAtUtc = clock.GetUtcNow() }, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RequirementDetail> EditRequirementAsync(EditRequirement request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(request.WorkspaceId, async writer =>
        {
            var changed = new Requirement(request.RequirementId, request.Description);
            Requirement retained = await DesignerRules.GetRequirementAsync(writer, request.WorkspaceId, changed.Id, cancellationToken)
                .ConfigureAwait(false);
            DesignerRules.RequireWording(request.ExpectedVersion, retained.Description);
            await writer.SaveAsync(request.WorkspaceId, changed, cancellationToken).ConfigureAwait(false);
            return DesignerViews.Map(changed);
        }, cancellationToken)).ConfigureAwait(false);
    }
}
