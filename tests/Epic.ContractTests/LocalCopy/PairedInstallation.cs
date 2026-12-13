using System.Text;
using System.Text.Json;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.LocalCopy;

/// <summary>
/// A connected installation and its host, each over a real database of its own that knows the same workspace. The
/// tools are called by name through the MCP pipeline, and the host is the reference host of the Index API.
/// </summary>
internal sealed class PairedInstallation : IAsyncDisposable
{
    private readonly TemporaryDirectory _storage;

    private PairedInstallation(TemporaryDirectory storage, ConnectedIndexServer server, IndexTestApplication onThisPc, IndexTestApplication onTheHost,
        InterruptibleHost network)
    {
        _storage = storage;
        Server = server;
        OnThisPc = onThisPc;
        OnTheHost = onTheHost;
        Network = network;
    }

    /// <summary>
    /// Gets the installation on this PC, with a client that answers questions as the test says.
    /// </summary>
    internal ConnectedIndexServer Server { get; }

    /// <summary>
    /// Gets the Index operations over the database of this PC.
    /// </summary>
    internal IndexTestApplication OnThisPc { get; }

    /// <summary>
    /// Gets the Index operations over the database of the host.
    /// </summary>
    internal IndexTestApplication OnTheHost { get; }

    /// <summary>
    /// Gets the way from this PC to the host.
    /// </summary>
    internal InterruptibleHost Network { get; }

    /// <summary>
    /// Starts an installation on this PC and a host, both with the fixture workspace and without an index.
    /// </summary>
    /// <param name="answer">What the person answers to a question, or <see langword="null"/> for a client that cannot ask.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="offered">The operations that the host states, or <see langword="null"/> for all of them.</param>
    /// <param name="person">The sign-in on this PC, or <see langword="null"/> for one that stays the same.</param>
    /// <returns>The installation, which the caller disposes.</returns>
    internal static async Task<PairedInstallation> StartAsync(string? answer, CancellationToken cancellationToken,
        IReadOnlyList<string>? offered = null, PersonOnThisPc? person = null)
    {
        // Until the installation is returned, what was made is this method's own to release.
        var storage = new TemporaryDirectory();
        ConnectedIndexServer? server = null;
        InterruptibleHost? network = null;
        try
        {
            string pc = Path.Combine(storage.Path, "pc.db");
            string host = Path.Combine(storage.Path, "host.db");
            await PrepareAsync(pc, cancellationToken);
            await PrepareAsync(host, cancellationToken);
            IndexTestApplication onTheHost = Application(host);
            network = new InterruptibleHost(new ReferenceIndexHost(onTheHost.Catalogs, onTheHost.Documents, ConnectedIndex.Token, onTheHost.Dossiers)
            {
                Offered = offered ?? IndexContractOperations.All
            });
            server = await ConnectedIndexServer.StartAsync(network, cancellationToken, tokens: person, localDatabase: pc, answer: answer);
            return new(storage, server, Application(pc), onTheHost, network);
        }
        catch
        {
            await ReleaseAsync(storage, server, network);
            throw;
        }
    }

    /// <summary>
    /// Calls a tool that answers a model in text and reads the JSON of its first block.
    /// </summary>
    /// <param name="tool">Name of the tool.</param>
    /// <param name="arguments">The arguments, as the members of an object.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The receipt or the preview.</returns>
    internal async Task<JsonElement> AskAsync(string tool, object arguments, CancellationToken cancellationToken)
    {
        CallToolResult result = await Server.CallAsync(tool, arguments, cancellationToken);
        return JsonElement.Parse(result.Content.OfType<TextContentBlock>().First().Text);
    }

    /// <summary>
    /// Reads every row of every table of one of the two databases as text, so that two readings tell whether
    /// anything changed in between.
    /// </summary>
    /// <param name="onTheHost">Whether to read the database of the host and not that of this PC.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The content of the database.</returns>
    internal async Task<string> ContentAsync(bool onTheHost, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_storage.Path, onTheHost ? "host.db" : "pc.db"),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await connection.OpenAsync(cancellationToken);
        var tables = new List<string>();
        await using (SqliteCommand list = connection.CreateCommand())
        {
            list.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
            await using SqliteDataReader names = await list.ExecuteReaderAsync(cancellationToken);
            while (await names.ReadAsync(cancellationToken))
            {
                tables.Add(names.GetString(0));
            }
        }

        var content = new StringBuilder();
        foreach (string table in tables)
        {
            await using SqliteCommand read = connection.CreateCommand();
#pragma warning disable CA2100 // The names are those of the database's own tables.
            read.CommandText = $"SELECT * FROM \"{table}\" ORDER BY rowid";
#pragma warning restore CA2100
            await using SqliteDataReader rows = await read.ExecuteReaderAsync(cancellationToken);
            while (await rows.ReadAsync(cancellationToken))
            {
                content.Append(table);
                for (int column = 0; column < rows.FieldCount; column++)
                {
                    object value = rows.GetValue(column);
                    content.Append('|').Append(value is byte[] bytes ? Convert.ToHexString(bytes) : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                }

                content.Append('\n');
            }
        }

        return content.ToString();
    }

    /// <summary>
    /// Stops the installation and removes both databases.
    /// </summary>
    public ValueTask DisposeAsync() => ReleaseAsync(_storage, Server, Network);

    // The databases go last, after everything that has them open, and also when something before them fails to stop.
    private static async ValueTask ReleaseAsync(TemporaryDirectory storage, ConnectedIndexServer? server, InterruptibleHost? network)
    {
        try
        {
            if (server is not null)
            {
                await server.DisposeAsync();
            }

            network?.Dispose();
        }
        finally
        {
            storage.Dispose();
        }
    }

    private static IndexTestApplication Application(string database) =>
        new(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database)));

    private static async Task PrepareAsync(string database, CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
    }
}
