using Epic.Index;
using Epic.Index.Data.Remote;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Testing;

/// <summary>
/// The Index operations of the connected storage as production registers them, over a host that a test supplies.
/// </summary>
internal sealed class ConnectedIndex : IAsyncDisposable
{
    /// <summary>
    /// The access token of the signed-in test person.
    /// </summary>
    internal const string Token = "access-token-one";

    /// <summary>
    /// The command line that a person is told to run when a sign-in is required.
    /// </summary>
    internal const string SignInCommand = "Epic.Mcp.Host sign-in --host https://epic.test --client-id client-one";

    private readonly HostTransport _transport;
    private readonly ServiceProvider _services;

    /// <summary>
    /// Connects the Index operations to a host.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="tokens">The token source. Without one, a fixed token is used.</param>
    /// <param name="pageBytes">The size of a page to ask the host for. Without one, the size local Epic asks for by itself.</param>
    /// <param name="clock">
    /// The clock that measures the read of a list and how long an answer about the contract is kept. Without one, the
    /// clock of the system. The time limit of one request is not measured by it.
    /// </param>
    internal ConnectedIndex(HttpMessageHandler host, IHostAccessTokens? tokens = null, int? pageBytes = null, TimeProvider? clock = null)
    {
        _transport = new(host, TimeSpan.FromSeconds(30));
        var services = new ServiceCollection();
        Register(services, _transport, tokens ?? new FixedHostTokens(Token));
        if (clock is not null)
        {
            services.AddSingleton(clock);
        }

        services.AddHostConnection(Settings);
        if (pageBytes is { } bytes)
        {
            services.AddIndexDataRemote(bytes);
        }
        else
        {
            services.AddIndexDataRemote();
        }

        _services = services.BuildServiceProvider();
    }

    /// <summary>
    /// Gets the settings of a connected installation in tests.
    /// </summary>
    internal static HostSettings Settings { get; } =
        new(HostAddress.TryCreate("https://epic.test", out HostAddress? address, out _) ? address : throw new InvalidOperationException(),
            "client-one", SignInCommand);

    internal IIndexCatalogs Catalogs => Operations.Catalogs;

    internal IIndexDocuments Documents => Operations.Documents;

    internal IIndexDossiers Dossiers => Operations.Dossiers;

    internal IndexOperations Operations => _services.GetRequiredKeyedService<IndexOperations>(IndexStorage.Connected);

    internal IIndexViewAccess ViewAccess => _services.GetRequiredKeyedService<IIndexViewAccess>(IndexStorage.Connected);

    /// <summary>
    /// Puts a test's transport and token source where production would create its own.
    /// </summary>
    internal static void Register(IServiceCollection services, HostTransport transport, IHostAccessTokens tokens)
    {
        services.AddSingleton(transport);
        services.AddSingleton(tokens);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _transport.Dispose();
    }
}
