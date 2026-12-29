using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.DesignerReading;
using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Infra.Git;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// The local MCP server of a PC with the Designer module, composed as the program composes it: on the database of the
/// PC, and with a host connection when the PC is connected. The database has the workspace of the host, so the same
/// workspace ID has models in both storages.
/// </summary>
internal sealed class ConnectedDesignerPc : IAsyncDisposable
{
    /// <summary>
    /// What this PC says that a person does to allow source text.
    /// </summary>
    internal const string SourceTextInstruction = "Set the test setting.";

    private readonly TemporaryDirectory _directory;
    private readonly InMemoryMcpSession _session;

    private ConnectedDesignerPc(TemporaryDirectory directory, InMemoryMcpSession session)
    {
        _directory = directory;
        _session = session;
    }

    /// <summary>
    /// Gets the Designer services of the database of the PC, as the server resolves them without a key.
    /// </summary>
    internal IDesignerDefinitions Definitions => _session.Services.GetRequiredService<IDesignerDefinitions>();

    /// <summary>
    /// Gets a service of the database of the PC, as the server resolves it without a key.
    /// </summary>
    internal T Local<T>() where T : notnull => _session.Services.GetRequiredService<T>();

    /// <summary>
    /// Creates the database of the PC with the workspace of the host and starts the server.
    /// </summary>
    /// <param name="transport">The transport to the host, or <see langword="null"/> for a PC on its own.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="tokens">The token source of the sign-in. Without one, the token of the test person.</param>
    /// <param name="git">The Git provider as this PC reads it. Without one, no test may reach it.</param>
    /// <param name="boards">The work-item provider as this PC reads it, or <see langword="null"/> for none.</param>
    /// <param name="clock">The clock of this PC. Without one, the clock of the system.</param>
    /// <param name="sourceText">Whether the person let this PC send source text to the host.</param>
    /// <returns>The PC.</returns>
    internal static async Task<ConnectedDesignerPc> StartAsync(HostTransport? transport, CancellationToken cancellationToken,
        IHostAccessTokens? tokens = null, IHostedGitSourceReader? git = null, IWorkspaceWorkItemProvider? boards = null,
        TimeProvider? clock = null, bool sourceText = false)
    {
        var directory = new TemporaryDirectory();
        try
        {
            string file = Path.Combine(directory.Path, "pc.db");
            await EpicDatabaseMigrator.ApplyAsync(file, cancellationToken);
            RegisterWorkspace(file, cancellationToken);
            DesignerModule module = LocalDesignerModule.Create(file, transport is null ? null : ConnectedIndex.Settings with
            {
                SourceTextAllowed = sourceText,
                SourceTextInstruction = SourceTextInstruction
            });
            InMemoryMcpSession session = await InMemoryMcpSession.StartAsync(module, services =>
            {
                services.AddWorkspacePersistence(file, WorkspaceAccess.Only(ConnectedDesignerHost.Workspace));
                services.AddSingleton(git ?? new UnreachedGitSource());
                if (clock is not null)
                {
                    services.AddSingleton(clock);
                }

                services.AddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
                services.AddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
                if (boards is not null)
                {
                    services.AddSingleton(boards);
                }

                if (transport is not null)
                {
                    ConnectedIndex.Register(services, transport, tokens ?? new FixedHostTokens(ConnectedIndex.Token));
                }

                module.ConfigureServices(services);
                services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
            }, cancellationToken);
            return new(directory, session);
        }
        catch
        {
            directory.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Calls a tool of the PC with the members of an object as its arguments.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The result.</returns>
    internal async Task<CallToolResult> CallAsync(string tool, object arguments, CancellationToken cancellationToken) =>
        await _session.Client.CallToolAsync(tool,
            JsonSerializer.SerializeToElement(arguments, ModuleContract.Json).EnumerateObject()
                .ToDictionary(member => member.Name, member => (object?)member.Value),
            cancellationToken: cancellationToken);

    /// <summary>
    /// Reads the structured content of a successful result.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The content.</returns>
    /// <exception cref="InvalidOperationException">The call failed.</exception>
    internal static JsonObject Content(CallToolResult result) =>
        result.IsError is not true && result.StructuredContent is { } content
            ? JsonNode.Parse(content.GetRawText())!.AsObject()
            : throw new InvalidOperationException("The call failed: " + ConnectedIndexServer.MessageOf(result));

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }

    private static void RegisterWorkspace(string file, CancellationToken cancellationToken)
    {
        var registrations = new ServiceCollection();
        registrations.AddWorkspacePersistence(file, WorkspaceAccess.Unrestricted);
        using ServiceProvider provider = registrations.BuildServiceProvider();
        var workspace = new WorkspaceModel(ConnectedDesignerHost.Workspace, WorkspaceCatalogScope.OrganizationId, "pc", "PC");
        if (!provider.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .TryRegister(workspace, new Dictionary<Guid, (string Path, string? ShortName)>(), cancellationToken))
        {
            throw new InvalidOperationException("The PC could not register its workspace.");
        }
    }
}
