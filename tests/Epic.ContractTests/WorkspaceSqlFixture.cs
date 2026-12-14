using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests;

/// <summary>
/// Keeps fixture setup independent of the adapter's private CLR mappings.
/// </summary>
internal static class WorkspaceSqlFixture
{
    /// <summary>
    /// Establishes catalog scope through the deployed schema.
    /// </summary>
    internal static void InsertWorkspace(this DbContext db, string id, string organization, string code, string name) =>
        db.Database.ExecuteSql($"INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES ({id}, {organization}, {code}, {name})");

    /// <summary>
    /// Supplies repository identity independently of checkout membership.
    /// </summary>
    internal static void InsertRepository(this DbContext db, string id, string organization, string ownerWorkspaceId, string origin, string? shortName = null) =>
        db.Database.ExecuteSql($"INSERT INTO Repositories (RepositoryId, OrganizationId, OwnerWorkspaceId, Origin, ShortName) VALUES ({id}, {organization}, {ownerWorkspaceId}, {origin}, {shortName})");

    /// <summary>
    /// Seeds an owned repository that has no active checkout.
    /// </summary>
    internal static void InsertReleasedRepository(this DbContext db, string id, string organization, string origin, string? shortName = null)
    {
        string owner = Guid.NewGuid().ToString("D");
        db.InsertWorkspace(owner, organization, owner[..20], "Retained workspace");
        db.InsertRepository(id, organization, owner, origin, shortName);
    }

    /// <summary>
    /// Seeds schemas that precede durable workspace ownership.
    /// </summary>
    internal static void InsertLegacyRepository(this DbContext db, string id, string organization, string origin, string? shortName = null) =>
        db.Database.ExecuteSql($"INSERT INTO Repositories (RepositoryId, OrganizationId, Origin, ShortName) VALUES ({id}, {organization}, {origin}, {shortName})");

    /// <summary>
    /// Exercises membership constraints without depending on the adapter's row classes.
    /// </summary>
    internal static void InsertCheckout(this DbContext db, string repository, string workspace, string organization,
        string name, string nameKey, string? path) =>
        db.Database.ExecuteSql($"INSERT INTO WorkspaceRepositories (RepositoryId, WorkspaceId, OrganizationId, CheckoutName, CheckoutNameKey, CheckoutPath) VALUES ({repository}, {workspace}, {organization}, {name}, {nameKey}, {path})");

    /// <summary>
    /// Arranges a context binding the adapter itself would not write.
    /// </summary>
    internal static void InsertContextBinding(this DbContext db, string organization, string authority, string scope, string externalId, string workspace) =>
        db.Database.ExecuteSql($"INSERT INTO WorkspaceContextBindings (OrganizationId, Authority, Scope, ExternalId, WorkspaceId) VALUES ({organization}, {authority}, {scope}, {externalId}, {workspace})");

    /// <summary>
    /// Establishes the endpoint scope required by hosted remote fixtures.
    /// </summary>
    internal static void InsertProvider(this DbContext db, string id, string organization, string provider, string url) =>
        db.Database.ExecuteSql($"INSERT INTO ProviderConnections (ConnectionId, OrganizationId, Provider, ServiceUrl) VALUES ({id}, {organization}, {provider}, {url})");

    /// <summary>
    /// Arranges a checkout operation row the adapter itself would not write, such as a damaged one.
    /// </summary>
    internal static void InsertCheckoutOperation(this DbContext db, string id, string workspace, string organization, string name,
        string nameKey, string kind, string? subject, string host, long heartbeatTicks, string? failure) =>
        db.Database.ExecuteSql($"INSERT INTO WorkspaceCheckoutOperations (OperationId, WorkspaceId, OrganizationId, CheckoutName, CheckoutNameKey, Kind, Subject, HostId, HeartbeatUtc, Failure) VALUES ({id}, {workspace}, {organization}, {name}, {nameKey}, {kind}, {subject}, {host}, {heartbeatTicks}, {failure})");

    /// <summary>
    /// Allows resolved and unresolved provider observations to be arranged independently.
    /// </summary>
    internal static void InsertRemote(this DbContext db, string repository, int ordinal, string organization, string url,
        string? connection, string? locator, string? identity) =>
        db.Database.ExecuteSql($"INSERT INTO RepositoryRemotes (RepositoryId, Ordinal, OrganizationId, CloneUrl, ConnectionId, RepositoryLocator, ProviderIdentity) VALUES ({repository}, {ordinal}, {organization}, {url}, {connection}, {locator}, {identity})");
}
