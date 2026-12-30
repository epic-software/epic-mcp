using System.Net;
using Epic.Configuration;
using Epic.Mcp;
using Microsoft.Extensions.Logging.Console;

namespace Epic.Mcp.Host;

/// <summary>
/// Owns the service provider, initialization barrier and transport lifetime.
/// </summary>
public static class ModuleHost
{
    /// <summary>
    /// Runs a caller-supplied composition through the production startup and transport lifetime.
    /// </summary>
    /// <param name="args">Host command-line arguments.</param>
    /// <param name="compose">Validated release or caller-owned composition. Factories run before host registration.</param>
    /// <param name="dashboardMode">Serve the packaged browser app with an in-process MCP session.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(string[] args, Func<IReadOnlyList<IMcpModule>> compose, bool dashboardMode = false)
    {
        try
        {
            IReadOnlyList<IMcpModule> modules = compose();
            await using Dashboard? dashboard = dashboardMode ? new Dashboard() : null;
            var uiUrl = dashboardMode ? null : Environment.GetEnvironmentVariable("MCP_UI_URL");
            var uiToken = Environment.GetEnvironmentVariable("MCP_UI_TOKEN");
            IPEndPoint? uiEndpoint = uiUrl is null ? null : UiEndpoints.ValidateConfiguration(uiUrl, uiToken);

            IHostApplicationBuilder builder = uiEndpoint is null && dashboard is null
                ? Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(args)
                : WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    Args = args,
                    ContentRootPath = dashboardMode ? AppContext.BaseDirectory : null
                });
            if (builder is WebApplicationBuilder web)
            {
                web.WebHost.PreferHostingUrls(false);
                web.WebHost.ConfigureKestrel(options =>
                {
                    // The UI's listener must come from the validated endpoint, including after configuration reloads.
                    options.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
                    if (dashboard is not null)
                    {
                        dashboard.Listen(options);
                    }
                    else
                    {
                        options.Listen(uiEndpoint!);
                    }
                });
            }

            builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            }));
            builder.Logging.ClearProviders();
            if (dashboardMode)
            {
                builder.Logging.SetMinimumLevel(LogLevel.Warning);
            }
            builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
            builder.Services.Configure<ConsoleLoggerOptions>(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
            var permissions = new CapabilityAuthorization(Environment.GetEnvironmentVariable("MCP_ALLOWED_ACTIONS"));
            using var authorization = new RateLimitedAuthorization(permissions);
            var registry = new CapabilityRegistry(modules.ToArray());
            builder.Services.AddSingleton<ICapabilityAuthorization>(authorization);
            builder.Services.AddSingleton(registry);
            builder.Services.AddSingleton<ICapabilityAvailability>(registry);
            // Traces leave only when the standard OTEL_* variables name an exporter; logs stay on standard error.
            bool tracing = HostTelemetry.AddIfRequested(builder.Services, Environment.GetEnvironmentVariable, ServerIdentity.Create().Version);
            IMcpServerBuilder mcp = builder.Services.AddEpicServer();
            if (dashboard is not null)
            {
                dashboard.UseTransport(mcp);
            }
            else
            {
                mcp.WithStdioServerTransport();
            }
            foreach (IMcpModule item in modules)
            {
                try
                {
                    var before = builder.Services.Count;
                    item.ConfigureServices(builder.Services);
                    registry.ServiceRegistrationCounts.Add(item.Id, builder.Services.Count - before);
                    item.ConfigureMcp(mcp);
                }
                catch (Exception error) when (error is not OperationCanceledException) { throw new ModuleException("MOD020", $"Registration failed for '{item.Id}'.", error); }
            }

            using IHost host = builder is WebApplicationBuilder application ? application.Build() : ((HostApplicationBuilder)builder).Build();
            IEnumerable<string> moduleActions = modules.SelectMany(module => module.Capabilities.Select(capability => capability.Action)
                .Concat(module.ToolOnlyActions));
            IEnumerable<string> settingsActions = host.Services.GetServices<IConfigurationOwner>()
                .Select(owner => owner.DescribePage()).SelectMany(page => new[] { page.ReadAction, page.SaveAction });
            permissions.ValidateKnownActions(moduleActions.Concat(settingsActions));

            ILoggerFactory loggers = host.Services.GetRequiredService<ILoggerFactory>();
            using var operationFailures = OperationFailureLog.Start(loggers);
            ILogger logger = loggers.CreateLogger("Epic.Mcp.Startup");
            logger.LogInformation("Capability policy: {Policy}", permissions.Policy);
            if (tracing)
            {
                logger.LogInformation("Tracing: exporting over OTLP as configured by the OTEL_* environment variables");
            }

            foreach (IMcpModule item in modules)
            {
                try
                {
                    await item.InitializeAsync(host.Services, host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
                    registry.Initialized(item.Id);
                    logger.LogInformation("Initialized module {ModuleId}", item.Id);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    var code = error is FileNotFoundException or FileLoadException or BadImageFormatException ? "MOD020" : "MOD030";
                    throw new ModuleException(code, $"Initialization failed for '{item.Id}'.", error);
                }
            }
            registry.MarkReady();
            if (host is WebApplication app)
            {
                if (dashboard is not null)
                {
                    dashboard.Map(app);
                }
                else
                {
                    UiEndpoints.Map(app, modules, registry, uiToken!, uiEndpoint!.Address);
                }
            }

            await host.StartAsync();
            if (dashboard is not null)
            {
                await dashboard.OpenAsync(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
            }
            logger.LogInformation("Composition ready with {ModuleCount} modules", modules.Count);
            await host.WaitForShutdownAsync();
            // The provider owns every selected service through shutdown.
            Diagnostics.WriteShutdown(registry);
            return 0;
        }
        catch (ModuleException error)
        {
            Console.Error.WriteLine(StartupFailure.Format(error));
            return 1;
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(StartupFailure.Format(error));
            return 1;
        }
    }
}
