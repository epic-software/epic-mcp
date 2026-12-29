using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Epic.ContractTests.DesignerRequests;
using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Api;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// A shared host in the test process, composed as a host composes it: the Designer module on the database of the host,
/// declared as a shared host, with its tools offered over MCP and the Designer API mapped. The API resolves the
/// pipeline that the module registered. A PC reaches the host through the remote Designer services over the signed-in
/// host connection.
/// </summary>
internal sealed class ConnectedDesignerHost : IAsyncDisposable
{
    /// <summary>
    /// The workspace that the catalogue of the host serves.
    /// </summary>
    internal static readonly Guid Workspace = new("70000000-0000-0000-0000-000000000001");

    /// <summary>
    /// A workspace of the database that the catalogue of the host does not serve, to anybody.
    /// </summary>
    internal static readonly Guid Hidden = new("70000000-0000-0000-0000-000000000002");

    /// <summary>
    /// The subject of the signed-in person, as the host knows the person.
    /// </summary>
    internal const string Subject = "person-one";

    /// <summary>
    /// The time that the clock of the host shows.
    /// </summary>
    internal static readonly DateTimeOffset Now = new(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);

    private const string TestScheme = "Test";

    private readonly TemporaryDirectory _directory;
    private readonly WebApplication _app;
    private readonly HostTransport _transport;
    private readonly ServiceProvider _client;

    private ConnectedDesignerHost(TemporaryDirectory directory, WebApplication app, HostTransport transport, ServiceProvider client,
        McpClient tools, HashSet<string> granted, ConcurrentQueue<CapabilityCheck> demands, SignedInPerson person)
    {
        Person = person;
        _directory = directory;
        _app = app;
        _transport = transport;
        _client = client;
        Tools = tools;
        Granted = granted;
        Demands = demands;
    }

    /// <summary>
    /// Gets a client of the MCP tools of the host, which the host offers next to its API.
    /// </summary>
    internal McpClient Tools { get; }

    /// <summary>
    /// Gets the transport to the host, as a PC that is connected to it uses it.
    /// </summary>
    internal HostTransport Transport => _transport;

    /// <summary>
    /// Gets the policies that the signed-in person holds. A test removes one to take it away.
    /// </summary>
    internal HashSet<string> Granted { get; }

    /// <summary>
    /// Gets the person that the sign-in of the host names. A test changes it to send as somebody else.
    /// </summary>
    internal SignedInPerson Person { get; }

    /// <summary>
    /// Gets the path of the database of the host.
    /// </summary>
    internal string File => Path.Combine(_directory.Path, "shared.db");

    /// <summary>
    /// Gets every check that the pipeline of the host demanded.
    /// </summary>
    internal ConcurrentQueue<CapabilityCheck> Demands { get; }

    /// <summary>
    /// Gets the address of the host.
    /// </summary>
    internal Uri Origin => new(_app.Urls.Single());

    /// <summary>
    /// Gets a local service of the host, as the API resolves it.
    /// </summary>
    internal T Local<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    /// <summary>
    /// Gets a remote service of the PC, which calls the host. It is registered under the key of the connected storage.
    /// </summary>
    internal T Remote<T>() where T : notnull => _client.GetRequiredKeyedService<T>(DesignerStorage.Connected);

    /// <summary>
    /// Gets the Designer API of the host as the PC reaches it, with the one write primitive that the PC keeps.
    /// </summary>
    internal DesignerHost Api => _client.GetRequiredService<DesignerHost>();

    /// <summary>
    /// Creates the database with the two workspaces, starts the host and connects a PC to it.
    /// </summary>
    /// <param name="cancellationToken">Ends the setup.</param>
    /// <param name="subject">The subject that the sign-in of the host names.</param>
    /// <param name="evidence">True for a host whose storage keeps the evidence and work-item links that PCs record.</param>
    /// <returns>The host.</returns>
    internal static async Task<ConnectedDesignerHost> StartAsync(CancellationToken cancellationToken, string subject = Subject, bool evidence = false)
    {
        var directory = new TemporaryDirectory();
        string file = Path.Combine(directory.Path, "shared.db");
        await EpicDatabaseMigrator.ApplyAsync(file, cancellationToken);
        await RegisterWorkspacesAsync(file, cancellationToken);
        if (evidence)
        {
            RegisterServices(file);
        }

        var granted = new HashSet<string>(StringComparer.Ordinal) { DesignerEndpoints.ReadPolicy, DesignerEndpoints.WritePolicy };
        var demands = new ConcurrentQueue<CapabilityCheck>();
        var input = new Pipe();
        var output = new Pipe();
        var person = new SignedInPerson { Subject = subject };
        WebApplication app = Host(file, person, granted, demands, input, output, evidence);
        await app.StartAsync(cancellationToken);
        McpClient tools = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
            cancellationToken: cancellationToken);
        var transport = new HostTransport(new Loopback(new Uri(app.Urls.Single())), TimeSpan.FromSeconds(30));
        return new(directory, app, transport, Client(transport), tools, granted, demands, person);
    }

    /// <summary>
    /// Composes the Designer services over the database of the host for the workspace that the host does not serve, so
    /// that a test can store something in it.
    /// </summary>
    /// <returns>The services.</returns>
    internal ServiceProvider ServicesOfHidden()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWorkspacePersistence(File, WorkspaceAccess.Only(Hidden));
        services.AddSingleton<TimeProvider>(Clock());
        new DesignerModule(new DesignerKindStorage(File, InstallationKind.Shared, DesignerStoragePorts.Evidence)).ConfigureServices(services);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Connects the remote Designer services of a PC to a host, as production registers them.
    /// </summary>
    /// <param name="transport">The HTTP transport to the host.</param>
    /// <param name="tokens">The token source of the sign-in. Without one, the token of the test person.</param>
    /// <returns>The services of the PC.</returns>
    internal static ServiceProvider Client(HostTransport transport, IHostAccessTokens? tokens = null)
    {
        var services = new ServiceCollection();
        ConnectedIndex.Register(services, transport, tokens ?? new FixedHostTokens(ConnectedIndex.Token));
        services.AddHostConnection(ConnectedIndex.Settings);
        services.AddRemoteDesignerServices();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Sends one request to the host as the signed-in person, outside the remote services.
    /// </summary>
    /// <param name="request">The request, with a path relative to the host.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The status and the body of the answer.</returns>
    internal async Task<(int Status, string Body)> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { BaseAddress = Origin };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ConnectedIndex.Token);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    /// <summary>
    /// Reads the rows of the record of requests of the host.
    /// </summary>
    /// <returns>Type, door and asker of every row.</returns>
    internal (string Type, string Door, string? Asker)[] Rows()
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_directory.Path, "shared.db")};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Type, Door, Asker FROM Requests";
        using SqliteDataReader reader = command.ExecuteReader();
        var rows = new List<(string, string, string?)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        }

        return [.. rows];
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Tools.DisposeAsync();
        await _client.DisposeAsync();
        _transport.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }

    private static async Task RegisterWorkspacesAsync(string file, CancellationToken cancellationToken)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(file, WorkspaceAccess.Unrestricted);
        services.AddSingleton<TimeProvider>(Clock());
        await using ServiceProvider provider = services.BuildServiceProvider();
        IWorkspaceRegistrationStorageService registration = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        foreach ((Guid id, string key) in new[] { (Workspace, "shared"), (Hidden, "hidden") })
        {
            if (!registration.TryRegister(new WorkspaceModel(id, WorkspaceCatalogScope.OrganizationId, key, key), new Dictionary<Guid, (string, string?)>(),
                cancellationToken))
            {
                throw new InvalidOperationException("A workspace of the host was not registered.");
            }
        }
    }

    // The tables of a PC tie a source and a work item to a provider connection. The database of a real host has no such
    // table and no such key, so only this test host needs a row for each service.
    private static void RegisterServices(string file)
    {
        using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        connection.Open();
        foreach ((string provider, string service) in new[] { ("GitHub", "https://github.com/"), ("AzureDevOps", "https://dev.azure.com/northwind") })
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO ProviderConnections (ConnectionId, OrganizationId, Provider, ServiceUrl) VALUES ($id, $organization, $provider, $service);
                INSERT INTO WorkspaceProviderConnections (WorkspaceId, ConnectionId, OrganizationId)
                    VALUES ($workspace, $id, $organization), ($hidden, $id, $organization);
                """;
            command.Parameters.AddWithValue("$id", ProviderService.IdentityOf(provider, new Uri(service)).ToString("D"));
            command.Parameters.AddWithValue("$organization", WorkspaceCatalogScope.OrganizationId.ToString("D"));
            command.Parameters.AddWithValue("$provider", provider);
            command.Parameters.AddWithValue("$service", service);
            command.Parameters.AddWithValue("$workspace", Workspace.ToString("D"));
            command.Parameters.AddWithValue("$hidden", Hidden.ToString("D"));
            command.ExecuteNonQuery();
        }
    }

    // The module registers the services, the request log and the pipeline; the host adds what is its own: the workspaces
    // a person may see, the authorization, the subject of the sign-in, and the transport of its MCP tools.
    private static WebApplication Host(string file, SignedInPerson person, HashSet<string> granted, ConcurrentQueue<CapabilityCheck> demands, Pipe input,
        Pipe output, bool evidence)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddWorkspacePersistence(file, WorkspaceAccess.Only(Workspace));
        builder.Services.AddSingleton<TimeProvider>(Clock());
        var module = new DesignerModule(new DesignerKindStorage(file, InstallationKind.Shared,
            evidence ? DesignerStoragePorts.Evidence : DesignerStoragePorts.None));
        module.ConfigureServices(builder.Services);
        builder.Services.AddSingleton<ICapabilityAuthorization>(new RecordingAuthorization(demands));
        builder.Services.AddDesignerApi(_ => person.Subject);
        module.ConfigureMcp(builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream())
            .WithToolBoundary());
        builder.Services.AddAuthentication(TestScheme).AddScheme<AuthenticationSchemeOptions, SignedIn>(TestScheme, null);
        builder.Services.AddAuthorization(options =>
        {
            foreach (string policy in new[] { DesignerEndpoints.ReadPolicy, DesignerEndpoints.WritePolicy })
            {
                options.AddPolicy(policy, rule => rule.RequireAuthenticatedUser().RequireAssertion(_ => granted.Contains(policy)));
            }
        });
        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapDesignerApi();
        return app;
    }

    private static FakeTimeProvider Clock() => new(Now);

    /// <summary>
    /// The person that the sign-in of the host names.
    /// </summary>
    internal sealed class SignedInPerson
    {
        /// <summary>
        /// Gets or sets the subject of the person.
        /// </summary>
        internal required string Subject { get; set; }
    }

    /// <summary>
    /// Signs in the request that carries the token of the test person.
    /// </summary>
    private sealed class SignedIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers.Authorization == "Bearer " + ConnectedIndex.Token
                ? AuthenticateResult.Success(new AuthenticationTicket(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, Subject)], Scheme.Name)), Scheme.Name))
                : AuthenticateResult.NoResult());
    }

    /// <summary>
    /// Allows every action and keeps every check that the pipeline demanded.
    /// </summary>
    private sealed class RecordingAuthorization(ConcurrentQueue<CapabilityCheck> demands) : ICapabilityAuthorization
    {
        public bool Allows(string action) => true;

        public void Demand(string action)
        {
        }

        public void Demand(CapabilityCheck check) => demands.Enqueue(check);
    }

    /// <summary>
    /// Sends every request of the transport to the host in the test process.
    /// </summary>
    private sealed class Loopback(Uri origin) : DelegatingHandler(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri requested = request.RequestUri!;
            request.RequestUri = new Uri(origin, requested.PathAndQuery);
            try
            {
                return await base.SendAsync(request, cancellationToken);
            }
            finally
            {
                request.RequestUri = requested;
            }
        }
    }
}
