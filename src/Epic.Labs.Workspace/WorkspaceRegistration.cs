using Epic.Configuration;
using WorkspaceAggregate = Epic.Labs.Workspace.Domain.Workspace;

namespace Epic.Labs.Workspace;

/// <summary>Turns a setup draft and existing checkout folders into a local workspace.</summary>
internal sealed class WorkspaceRegistration(IWorkspaceRegistrationStore store, IRepositoryFolders folders)
{
    /// <summary>Scopes setup and repository reviews to the same installation catalog.</summary>
    internal static readonly Guid LocalOrganizationId = InstallationDefaults.OrganizationId;

    /// <summary>Gives each setup view a stable identity for launch retries.</summary>
    public WorkspaceEntry Entry(bool create = false)
    {
        var workspaces = Catalog();
        var firstWorkspace = workspaces.Length == 0;
        var workspace = workspaces.Length == 1 ? workspaces[0] : null;
        return create || firstWorkspace
            ? new("setup", firstWorkspace, Guid.NewGuid(), workspace, workspaces)
            : new("workspace", false, null, workspace, workspaces);
    }

    /// <summary>Lists registered workspace identities and their review destinations.</summary>
    public RegisteredWorkspace[] Catalog() => store.List(LocalOrganizationId);

    /// <summary>Delegates platform folder navigation through the filesystem port.</summary>
    public RepositoryFolderListing BrowseFolders(string? path, CancellationToken cancellationToken) => folders.Read(path, cancellationToken);

    /// <summary>Validates all folders before the catalog commits any registration.</summary>
    public RegisteredWorkspace Launch(Guid draftId, string name, WorkspaceRepositoryInput[] repositories, CancellationToken cancellationToken)
    {
        WorkspaceAggregate workspace;
        var checkouts = new Dictionary<Guid, (string Path, string? ShortName)>();
        try
        {
            workspace = new(draftId, LocalOrganizationId, draftId.ToString("N")[..20], name);
            var uniqueFolders = new HashSet<string>(folders.PathComparer);
            foreach (var input in repositories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = folders.NormalizeExistingFolder(input.Path);
                if (!uniqueFolders.Add(path)) throw new WorkspaceSetupException("Each repository folder can only be added once.");

                if (string.IsNullOrWhiteSpace(input.Name))
                    throw new WorkspaceSetupException("A repository name is required.");
                if (string.IsNullOrWhiteSpace(input.ShortKey))
                    throw new WorkspaceSetupException("A repository short key is required.");

                var repository = workspace.CreateRepository(input.Name.Trim(), shortName: input.ShortKey.Trim());
                checkouts.Add(repository.Id, (path, repository.ShortName));
            }
        }
        catch (ArgumentException error)
        {
            throw new WorkspaceSetupException(error.Message);
        }
        catch (InvalidOperationException error)
        {
            throw new WorkspaceSetupException(error.Message);
        }

        if (!store.TryRegister(workspace, checkouts, cancellationToken))
            throw new WorkspaceSetupException("This setup was already used to launch a workspace. Open a new setup to create another one.");
        // A successful retry may have built new in-memory IDs. Only the catalog owns the persisted IDs.
        return Catalog().Single(item => item.Id == workspace.Id);
    }
}

/// <summary>Tells the view whether to show setup or open the existing workspace.</summary>
internal sealed record WorkspaceEntry(string Mode, bool FirstWorkspace, Guid? DraftId, RegisteredWorkspace? Workspace, RegisteredWorkspace[] Workspaces);

/// <summary>
/// Keeps user-chosen repository labels independent of the selected folder path.
/// </summary>
internal sealed record WorkspaceRepositoryInput(string Path, string Name, string ShortKey);

/// <summary>Keeps the navigation and review destinations tied to their registered workspace.</summary>
internal sealed record RegisteredWorkspace(Guid Id, string Code, string Name, RegisteredRepository[] Repositories);

/// <summary>Identifies a registered checkout without contacting its provider.</summary>
internal sealed record RegisteredRepository(Guid Id, string Name, string ShortKey);
