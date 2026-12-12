using Epic.CompositionHost;
using Epic.Mcp.Host;

if (Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "blocking-startup"
    && Environment.GetEnvironmentVariable("EPIC_FIXTURE_STARTUP_FILE") is { } marker)
{
    await Console.Out.WriteLineAsync("Startup probe stdout.");
    await Console.Error.WriteLineAsync("Startup probe stderr.");
    await File.WriteAllTextAsync(marker, FormattableString.Invariant($"{Environment.ProcessId}\r\n"));
    await Task.Delay(Timeout.InfiniteTimeSpan);
    return 0;
}

return await ModuleHost.RunAsync(args, () =>
{
    if (Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "hosted-flag-source")
    {
        return
        [
            .. ModuleComposition.Create(ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES")), ModuleCatalog.Registrations),
            new HostedFlagSourceModule()
        ];
    }

    ModuleRegistration[] registrations = ModuleCatalog.Registrations.Select(registration =>
        registration.Id is "index" or "reviews"
            ? registration with { Create = () => new ProbeModule(registration.Id) }
            : registration).ToArray();
    return ModuleComposition.Create(ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES")), registrations);
});
