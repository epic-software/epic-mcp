using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Epic.Mcp;

namespace Epic.Mcp.Host;

/// <summary>
/// Keeps the optional loopback shell in host infrastructure and dispatches selected module actions.
/// </summary>
internal static class UiEndpoints
{
    /// <summary>
    /// Rejects non-loopback HTTP binding or short/missing bearer secrets before serving.
    /// </summary>
    /// <param name="url">Absolute loopback HTTP URL; remote binding and HTTPS are outside this baseline.</param>
    /// <param name="token">Bearer secret of at least 32 UTF-16 units.</param>
    /// <returns>The sole TCP endpoint permitted to serve the UI.</returns>
    /// <exception cref="ModuleException">MOD003 identifies invalid UI configuration.</exception>
    internal static IPEndPoint ValidateConfiguration(string url, string? token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != "http" ||
            uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0 ||
            !IPAddress.TryParse(uri.Host, out IPAddress? address) || !IPAddress.IsLoopback(address) || token is null || token.Length < 32)
        {
            throw new ModuleException("MOD003", "UI requires an explicit loopback HTTP URL and MCP_UI_TOKEN of at least 32 characters.");
        }

        return new(address, uri.Port);
    }

    /// <summary>
    /// Maps shell, capability, action and gated diagnostic routes before the host starts.
    /// </summary>
    /// <remarks>
    /// Shell and bootstrap are public on loopback. Other routes require the token. Hiding a capability never replaces server-side permission enforcement.
    /// Every route answers 403 to a request whose Host header, or Origin header when present, names anything but the
    /// listening loopback address and port, so a page that rebinds its own host name to loopback reaches nothing.
    /// </remarks>
    /// <param name="app">Built host application; middleware has not begun serving.</param>
    /// <param name="modules">Successfully initialized modules.</param>
    /// <param name="registry">Ready capability registry.</param>
    /// <param name="token">Validated bearer secret; only a fixed-time SHA256 comparison is retained.</param>
    /// <param name="address">The validated loopback address the shell listens on.</param>
    public static void Map(WebApplication app, IReadOnlyList<IMcpModule> modules, CapabilityRegistry registry, string token, IPAddress address)
    {
        var handlers = app.Services.GetServices<IModuleActions>().ToDictionary(handler => handler.ModuleId, StringComparer.Ordinal);
        var httpActions = new Dictionary<string, (IModuleActions Handler, ModuleCapability Capability)>(StringComparer.Ordinal);
        foreach (IMcpModule item in modules)
        {
            if (!handlers.TryGetValue(item.Id, out IModuleActions? handler))
            {
                continue;
            }

            foreach (ModuleCapability capability in item.Capabilities)
            {
                httpActions.Add(capability.Action, (handler, capability));
            }
        }

        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        var limiter = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = 500,
            Window = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
        app.Lifetime.ApplicationStopped.Register(limiter.Dispose);
        // The budget runs before authentication so token guessing is throttled like every other request.
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self' blob:; frame-ancestors 'none'; base-uri 'none'";
            using RateLimitLease lease = limiter.AttemptAcquire();
            if (!lease.IsAcquired) { context.Response.StatusCode = 429; return; }
            // The listener may have been given port 0, so the port is the one this connection arrived on.
            if (!UiRequestOrigin.IsLocal(context.Request.Host, context.Request.Headers.Origin, address, context.Connection.LocalPort))
            {
                context.Response.StatusCode = 403;
                return;
            }

            await next(context);
        });
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/" || context.Request.Path == "/shell.js" || context.Request.Path == "/workspace-management.css")
            {
                await next(context);
                return;
            }
            var supplied = context.Request.Headers.Authorization.ToString();
            if (!supplied.StartsWith("Bearer ", StringComparison.Ordinal) ||
                !CryptographicOperations.FixedTimeEquals(tokenHash, SHA256.HashData(Encoding.UTF8.GetBytes(supplied[7..]))))
            {
                context.Response.StatusCode = 401;
                return;
            }
            await next(context);
        });
        app.MapGet("/", () => Results.Content(Shell, "text/html"));
        app.MapGet("/shell.js", () => Results.Content(ShellScript, "text/javascript"));
        app.MapGet("/workspace-management.css", () => Results.Content(WorkspaceManagementUi.Styles, "text/css"));
        WorkspaceDeletionEndpoints.Map(app);
        app.MapGet("/health/ready", () => registry.Ready ? Results.Ok() : Results.StatusCode(503));
        object DescribeHttpCapabilities(ICapabilityAuthorization authorization) => new
        {
            registry.Ready,
            Modules = registry.Ready ? modules.Select(item => item.Id).ToArray() : [],
            Actions = registry.Ready ? httpActions.Keys.Where(authorization.Allows).Order(StringComparer.Ordinal).ToArray() : []
        };
        app.MapGet("/api/capabilities", DescribeHttpCapabilities);
        app.MapPost("/api/actions/{action}", async (string action, JsonElement input, HttpContext context) =>
        {
            if (!registry.Ready || !httpActions.TryGetValue(action, out (IModuleActions Handler, ModuleCapability Capability) route))
            {
                return Results.NotFound();
            }

            ModuleResult<object?> result = await route.Handler.InvokeAsync(route.Capability, input, context.RequestAborted);
            return result switch
            {
                ModuleResult<object?>.Succeeded success => Results.Json(success.Value, ModuleContract.Json),
                ModuleResult<object?>.Failed failed => Failure(failed.Failure)
            };
        });
        if (Diagnostics.Enabled)
        {
            app.MapGet("/_test/probe", (ICapabilityAuthorization authorization) =>
                Diagnostics.Snapshot(registry, DescribeHttpCapabilities(authorization)));
            app.MapPost("/_test/stop", (IHostApplicationLifetime lifetime) => { lifetime.StopApplication(); return Results.Ok(); });
        }
    }

    /// <summary>
    /// Maps the shared classified outcome to the loopback HTTP response.
    /// </summary>
    internal static IResult Failure(ToolFailure failure)
    {
        int status = failure.Failure switch
        {
            ModuleFailure.Validation => StatusCodes.Status400BadRequest,
            ModuleFailure.Forbidden => StatusCodes.Status403Forbidden,
            ModuleFailure.NotFound => StatusCodes.Status404NotFound,
            ModuleFailure.Conflict => StatusCodes.Status409Conflict,
            ModuleFailure.Throttled => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status503ServiceUnavailable
        };
        return Results.Json(failure, ModuleContract.Json, statusCode: status);
    }

    private const string Shell = """
        <!doctype html>
        <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width">
        <title>Epic MCP</title><link rel="stylesheet" href="/workspace-management.css"></head><body>
        <h1>Epic MCP</h1><form id="connect"><label>Access token <input id="token" type="password" autocomplete="off" required></label>
        <button>Connect</button></form><p id="status" role="status">Connect to view available capabilities.</p>
        <main><div id="modules"></div>
        """ + WorkspaceManagementUi.Markup + """
        </main><script src="/shell.js"></script></body></html>
        """;

    private const string ShellScript = """
        const form = document.querySelector('#connect');
        let connectionAttempt = 0;
        form.addEventListener('submit', async event => {
          event.preventDefault();
          const attempt = ++connectionAttempt;
          resetWorkspaceManagement();
          const main = document.querySelector('#modules');
          main.replaceChildren();
          const token = document.querySelector('#token').value;
          const headers = { Authorization: 'Bearer ' + token, 'Content-Type': 'application/json' };
          const status = document.querySelector('#status');
          const response = await fetch('/api/capabilities', { headers }).catch(() => undefined);
          if (attempt !== connectionAttempt) return;
          if (!response?.ok) { status.textContent = 'Connection denied.'; return; }
          const capabilities = await response.json();
          if (attempt !== connectionAttempt) return;
          status.textContent = capabilities.ready ? 'Ready' : 'Starting';
          for (const name of capabilities.modules) {
            const section = document.createElement('section');
            const title = document.createElement('h2'); title.textContent = name; section.append(title);
            for (const action of capabilities.actions.filter(action =>
              action.startsWith(name + '.'))) {
              const label = document.createElement('p'); label.textContent = action; section.append(label);
            }
            main.append(section);
          }
          void loadWorkspaceManagement(headers);
        });
        """ + "\n" + WorkspaceManagementUi.Script;
}
