using Epic.Mcp.Host;
using Epic.Mcp.Host.Hosted;
using Epic.Mcp.Hosting;

// The command line that a person is told to run to sign in starts with this program, as it runs now.
var program = RunningProgram.Of(Environment.ProcessPath, AppContext.BaseDirectory);

// A person runs these in a terminal. They serve no MCP client.
if (HostedCommand.Matches(args))
{
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, pressed) =>
    {
        pressed.Cancel = true;
        stop.Cancel();
    };
    return await HostedCommand.RunAsync(args, program, Environment.GetEnvironmentVariable, Console.Out, Console.Error, SystemBrowser.Open, null,
        stop.Token);
}

return await ModuleHost.RunAsync(args, () =>
{
    if (Environment.GetEnvironmentVariable("MCP_MODULE_ROOT") is not null)
    {
        throw new ModuleException("MOD003", "MCP_MODULE_ROOT is no longer supported. Install the complete release and select features with MCP_MODULES.");
    }
    var configuration = Environment.GetEnvironmentVariable("MCP_MODULES");
    IReadOnlyList<string> backend = ModuleSelection.Parse(configuration, out IReadOnlyList<string> requested);

    // Reviews is part of the Workspace UI, including in the existing installer profile.
    string[] enabled = configuration is null ? ["workspace"] : requested
        .Select(id => id == "reviews" ? "workspace" : id)
        .Where(id => id is "workspace" or "index" or "designer" or "backlog")
        .Distinct(StringComparer.Ordinal)
        .ToArray();
    var defaultModule = Environment.GetEnvironmentVariable("MCP_DEFAULT_MODULE")?.Trim();

    // The database path is read here, once, and handed to the modules. No module reads it from the process.
    string databasePath = LocalDatabase.ReadPath(Environment.GetEnvironmentVariable);
    return ModuleComposition.Create(backend, ModuleCatalog.ForApp(enabled, defaultModule, databasePath,
        HostedMode.ReadForServer(Environment.GetEnvironmentVariable, program, backend),
        Environment.GetEnvironmentVariable("OPENAI_API_KEY"), Environment.GetEnvironmentVariable("EPIC_REVIEW_MODEL"),
        Environment.GetEnvironmentVariable("EPIC_REVIEW_CODEX")));
});
