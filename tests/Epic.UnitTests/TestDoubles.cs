using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.UnitTests;

/// <summary>
/// Records what the Finding use case asks of storage and fails every call a case did not arrange.
/// </summary>
internal sealed class FindingStorageDouble : IFindingStorageService
{
    internal RetainedRegistration? Retained { get; set; }
    internal Exception? BeginFailure { get; set; }
    internal Func<string, CancellationToken, Task<RetainedFinding?>> Find { get; set; } = (_, _) => throw new InvalidOperationException("Unexpected retrieval.");
    internal Func<string?, CancellationToken, Task<IReadOnlyList<FindingListing>>> Query { get; set; } = (_, _) => throw new InvalidOperationException("Unexpected query.");
    internal Task CommitCompletion { get; set; } = Task.CompletedTask;
    internal List<Commit> Commits { get; } = [];
    internal int Calls { get; private set; }
    internal int Disposals { get; private set; }
    internal OperationKey? BegunKey { get; private set; }
    internal Guid BegunRepository { get; private set; }
    internal CancellationToken BeginToken { get; private set; }

    public Task<IFindingRegistrationTransaction> BeginRegistrationAsync(OperationKey operationKey, Guid repositoryId, CancellationToken cancellationToken)
    {
        Calls++;
        BegunKey = operationKey;
        BegunRepository = repositoryId;
        BeginToken = cancellationToken;
        return BeginFailure is null
            ? Task.FromResult<IFindingRegistrationTransaction>(new Transaction(this))
            : Task.FromException<IFindingRegistrationTransaction>(BeginFailure);
    }

    public Task<RetainedFinding?> FindAsync(string id, CancellationToken cancellationToken)
    {
        Calls++;
        return Find(id, cancellationToken);
    }

    public Task<IReadOnlyList<FindingListing>> QueryAsync(string? text, CancellationToken cancellationToken)
    {
        Calls++;
        return Query(text, cancellationToken);
    }

    public Task<bool> ReviseAsync(FindingId id, ConcernContentRevision revision, DateTimeOffset updatedAt, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Unexpected revision.");

    internal sealed record Commit(DomainFinding Finding, byte[] Fingerprint, PullRequest? PullRequest, CancellationToken Token);

    private sealed class Transaction(FindingStorageDouble owner) : IFindingRegistrationTransaction
    {
        public RetainedRegistration? Retained => owner.Retained;

        public Task CommitAsync(DomainFinding finding, ReadOnlyMemory<byte> fingerprint, PullRequest? pullRequest, CancellationToken cancellationToken)
        {
            owner.Commits.Add(new(finding, fingerprint.ToArray(), pullRequest, cancellationToken));
            return owner.CommitCompletion;
        }

        public ValueTask DisposeAsync()
        {
            owner.Disposals++;
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// Answers catalog registration lookups for one repository and fails every other catalog call.
/// </summary>
internal sealed class RepositoryCatalogDouble(Guid repositoryId, params HostedRepository[] hosted) : IWorkspaceCatalogQueryService
{
    internal int Lookups { get; private set; }

    public RepositoryRegistration? FindRepository(Guid id, CancellationToken cancellationToken = default)
    {
        Lookups++;
        return id == repositoryId ? new(id, hosted) : null;
    }

    public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

/// <summary>
/// Holds time still for a case.
/// </summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal sealed class ModuleDouble(string id, McpFeature[] features, ModuleCapability[]? capabilities = null) : IMcpModule
{
    public string Id => id;
    public IReadOnlyCollection<McpFeature> Features => features;
    public IReadOnlyCollection<ModuleCapability> Capabilities => capabilities ?? [];
    public void ConfigureServices(IServiceCollection services) => throw new InvalidOperationException("Metadata must not register services.");
    public void ConfigureMcp(IMcpServerBuilder server) => throw new InvalidOperationException("Metadata must not register primitives.");
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => throw new InvalidOperationException("Metadata must not initialize.");
}
