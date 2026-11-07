using Epic.Mcp;
using Epic.Mcp.Host;
using Microsoft.Extensions.Logging.Console;

try
{
    var selection = ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES"));
    var root = Environment.GetEnvironmentVariable("MCP_MODULE_ROOT") ?? Path.Combine(AppContext.BaseDirectory, "modules");
    var plans = new ModuleCatalog(root).ResolveAndValidate(selection);
    var modules = ModuleComposition.Load(plans);
    var uiUrl = Environment.GetEnvironmentVariable("MCP_UI_URL");
    var uiToken = Environment.GetEnvironmentVariable("MCP_UI_TOKEN");
    if (uiUrl is not null) UiEndpoints.ValidateConfiguration(uiUrl, uiToken);

    IHostApplicationBuilder builder = uiUrl is null
        ? Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(args)
        : WebApplication.CreateBuilder(args);
    if (builder is WebApplicationBuilder web) web.WebHost.UseUrls(uiUrl!);
    builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
    {
        ValidateScopes = true, ValidateOnBuild = true
    }));
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole();
    builder.Services.Configure<ConsoleLoggerOptions>(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization(Environment.GetEnvironmentVariable("MCP_ALLOWED_ACTIONS")));
    var registry = new CapabilityRegistry(modules.Select(item => item.Module).ToArray());
    builder.Services.AddSingleton<ICapabilityAuthorization>(authorization);
    builder.Services.AddSingleton(registry);
    builder.Services.AddSingleton<ICapabilityAvailability>(registry);
    builder.Services.AddSingleton<PromptSubmissionPipeline>();
    var mcp = builder.Services.AddMcpServer().WithStdioServerTransport();
    foreach (var item in modules)
    {
        try
        {
            var before = builder.Services.Count;
            item.Module.ConfigureServices(builder.Services);
            registry.ServiceRegistrationCounts.Add(item.Module.Id, builder.Services.Count - before);
            item.Module.ConfigureMcp(mcp);
        }
        catch (Exception error) { throw new ModuleException("MOD020", $"Registration failed for '{item.Module.Id}'.", error); }
    }

    using IHost host = builder is WebApplicationBuilder application ? application.Build() : ((HostApplicationBuilder)builder).Build();
    var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Epic.Mcp.Startup");
    foreach (var item in modules)
    {
        try
        {
            await item.Module.InitializeAsync(host.Services, host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
            registry.Initialized(item.Module.Id);
            logger.LogInformation("Initialized module {ModuleId}", item.Module.Id);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var code = error is FileNotFoundException or FileLoadException or BadImageFormatException ? "MOD020" : "MOD030";
            throw new ModuleException(code, $"Initialization failed for '{item.Module.Id}'.", error);
        }
    }
    registry.MarkReady();
    if (host is WebApplication app) UiEndpoints.Map(app, modules, registry, uiToken!);
    await host.StartAsync();
    logger.LogInformation("Composition ready with {ModuleCount} modules", modules.Count);
    await host.WaitForShutdownAsync();
    // The provider disposes selected services once; ALCs deliberately live until process exit.
    Diagnostics.WriteShutdown(registry);
    return 0;
}
catch (ModuleException error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
catch (Exception error)
{
    Console.Error.WriteLine($"MOD020: Host composition failed ({error.GetType().Name}).");
    return 1;
}
