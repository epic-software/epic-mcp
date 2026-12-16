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
    public RequirementDetail[] ListRequirements(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return store.Read(reader => reader.Requirements(workspaceId).Select(DesignerViews.Map).ToArray(), cancellationToken);
    }

    /// <inheritdoc />
    public Task<RequirementDetail> SaveRequirementAsync(Guid workspaceId, string id, string description, string? expectedVersion,
        CancellationToken cancellationToken) =>
        Task.FromResult(SaveRequirement(workspaceId, id, description, expectedVersion, cancellationToken));

    private RequirementDetail SaveRequirement(Guid workspaceId, string id, string description, string? expectedVersion, CancellationToken cancellationToken)
    {
        if (expectedVersion is not null)
        {
            return EditRequirement(new(workspaceId, id, description, expectedVersion), cancellationToken);
        }

        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return DesignerRules.Validate(() => store.Write(writer =>
        {
            var requirement = new Requirement(id, description);
            Requirement? retained = writer.Requirement(workspaceId, requirement.Id);
            if (retained is null)
            {
                writer.Save(workspaceId, requirement);
            }
            else if (retained.Description != requirement.Description)
            {
                throw new DesignerConflictException("This requirement ID already has different wording.");
            }

            return DesignerViews.Map(requirement);
        }, cancellationToken));
    }

    /// <inheritdoc />
    public StepRequirementLinkReceipt LinkRequirement(LinkStepRequirement request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        return DesignerRules.Validate(() => store.Write(writer =>
        {
            ProcessStep step = DesignerRules.GetStep(writer, request.WorkspaceId, request.StepId);
            DesignerRules.RequireActive(step);
            string id = Requirement.NormalizeId(request.RequirementId);
            Requirement? requirement = writer.Requirement(request.WorkspaceId, id);
            if (requirement is null)
            {
                requirement = new(id, request.Description ?? "");
                writer.Save(request.WorkspaceId, requirement);
            }
            else if (request.Description is not null && requirement.Description != new Requirement(id, request.Description).Description)
            {
                throw new DesignerConflictException("This requirement ID already has different wording.");
            }

            var link = new StepRequirement(request.WorkspaceId, request.StepId, id, null);
            writer.Save(link);
            return new StepRequirementLinkReceipt(link.StepId, DesignerViews.Map(requirement));
        }, cancellationToken));
    }

    /// <inheritdoc />
    public void UnlinkRequirement(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        store.Write(writer =>
        {
            if (writer.Link(workspaceId, stepId, id) is { UnlinkedAtUtc: null } link)
            {
                writer.Save(link with { UnlinkedAtUtc = clock.GetUtcNow() });
            }

            return true;
        }, cancellationToken);
    }

    /// <inheritdoc />
    public RequirementDetail EditRequirement(EditRequirement request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        return DesignerRules.Validate(() => store.Write(writer =>
        {
            var changed = new Requirement(request.RequirementId, request.Description);
            Requirement retained = DesignerRules.GetRequirement(writer, request.WorkspaceId, changed.Id);
            DesignerRules.RequireWording(request.ExpectedVersion, retained.Description);
            writer.Save(request.WorkspaceId, changed);
            return DesignerViews.Map(changed);
        }, cancellationToken));
    }
}
