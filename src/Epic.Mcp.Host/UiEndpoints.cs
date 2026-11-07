using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Epic.Mcp;
using ModelContextProtocol;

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
    /// <exception cref="ModuleException">MOD003 identifies invalid UI configuration.</exception>
    public static void ValidateConfiguration(string url, string? token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "http" ||
            !IPAddress.TryParse(uri.Host, out var address) || !IPAddress.IsLoopback(address) || token is null || token.Length < 32)
            throw new ModuleException("MOD003", "UI requires an explicit loopback HTTP URL and MCP_UI_TOKEN of at least 32 characters.");
    }

    /// <summary>
    /// Maps shell, capability, action and gated diagnostic routes before the host starts.
    /// </summary>
    /// <remarks>
    /// Shell and bootstrap are public on loopback. Other routes require the token. Hiding a capability never replaces server-side permission enforcement.
    /// </remarks>
    /// <param name="app">Built host application; middleware has not begun serving.</param>
    /// <param name="modules">Successfully initialized modules.</param>
    /// <param name="registry">Ready capability registry.</param>
    /// <param name="token">Validated bearer secret; only a fixed-time SHA256 comparison is retained.</param>
    public static void Map(WebApplication app, IReadOnlyList<LoadedModule> modules, CapabilityRegistry registry, string token)
    {
        var handlers = app.Services.GetServices<IModuleActions>().ToDictionary(handler => handler.ModuleId, StringComparer.Ordinal);
        var httpActions = new Dictionary<string, IModuleActions>(StringComparer.Ordinal);
        foreach (var item in modules)
        {
            if (!handlers.TryGetValue(item.Module.Id, out var handler)) continue;
            foreach (var capability in item.Module.Capabilities)
                httpActions.Add(capability.Action, handler);
        }

        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self' blob:; frame-ancestors 'none'; base-uri 'none'";
            if (context.Request.Path == "/" || context.Request.Path == "/shell.js") { await next(context); return; }
            var supplied = context.Request.Headers.Authorization.ToString();
            if (!supplied.StartsWith("Bearer ", StringComparison.Ordinal) ||
                !CryptographicOperations.FixedTimeEquals(tokenHash, SHA256.HashData(Encoding.UTF8.GetBytes(supplied[7..]))))
            {
                context.Response.StatusCode = 401;
                return;
            }
            await next(context);
        });
        var limiter = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = 500, Window = TimeSpan.FromSeconds(1), QueueLimit = 0, AutoReplenishment = true
        });
        app.Lifetime.ApplicationStopped.Register(limiter.Dispose);
        app.Use(async (context, next) =>
        {
            using var lease = limiter.AttemptAcquire();
            if (!lease.IsAcquired) { context.Response.StatusCode = 429; return; }
            try { await next(context); }
            catch (UnauthorizedAccessException) { context.Response.StatusCode = 403; }
            catch (Exception error) when (error is ArgumentException or JsonException or KeyNotFoundException or InvalidOperationException)
            { context.Response.StatusCode = 400; await context.Response.WriteAsJsonAsync(new { Error = "Invalid action input." }); }
            catch (McpException error)
            {
                var limited = error.Message == "Request limit exceeded. Retry later.";
                context.Response.StatusCode = limited ? 429 : 503;
                var message = limited ? "Request limit exceeded. Retry later." :
                    error.Message.StartsWith("MOD102:", StringComparison.Ordinal)
                    ? "MOD102: Registration outcome is uncertain. Reconcile using the same operation key."
                    : "MOD101: Module operation unavailable. Reconcile writes using the same operation key.";
                await context.Response.WriteAsJsonAsync(new { Error = message });
            }
        });
        app.MapGet("/", () => Results.Content(Shell, "text/html"));
        app.MapGet("/shell.js", () => Results.Content(ShellScript, "text/javascript"));
        app.MapGet("/health/ready", () => registry.Ready ? Results.Ok() : Results.StatusCode(503));
        object DescribeHttpCapabilities(ICapabilityAuthorization authorization) => new
        {
            registry.Ready,
            Modules = registry.Ready ? modules.Select(item => item.Module.Id).ToArray() : [],
            Actions = registry.Ready ? httpActions.Keys.Where(authorization.Allows).Order(StringComparer.Ordinal).ToArray() : []
        };
        app.MapGet("/api/capabilities", DescribeHttpCapabilities);
        app.MapPost("/api/actions/{action}", async (string action, JsonElement input, HttpContext context,
            ICapabilityAuthorization authorization) =>
        {
            if (!registry.Ready || !httpActions.TryGetValue(action, out var handler)) return Results.NotFound();
            if (!authorization.Allows(action)) return Results.StatusCode(403);
            if (input.ValueKind != JsonValueKind.Object) return Results.BadRequest();
            return Results.Json(await handler.InvokeAsync(action, input, context.RequestAborted), ModuleContract.Json);
        });
        app.MapPost("/api/submissions/evaluate", async (PromptEvaluationRequest request, PromptSubmissionPipeline pipeline, HttpContext context) =>
            Results.Json(new { Evaluation = await pipeline.EvaluateAsync(request.Prompt, context.RequestAborted) }, ModuleContract.Json));
        app.MapGet("/ui/prompt/efficiency.js", (ICapabilityAuthorization authorization) =>
        {
            if (!registry.Ready || !httpActions.ContainsKey("prompt.metrics.read")) return Results.NotFound();
            authorization.Demand("prompt.metrics.read");
            var module = modules.Single(item => item.Module.Id == "prompt-assistance");
            return Results.File(Path.Combine(module.Plan.Directory, "ui", "efficiency.js"), "text/javascript");
        });
        if (Diagnostics.Enabled)
        {
            app.MapGet("/_test/probe", (ICapabilityAuthorization authorization) =>
                Diagnostics.Snapshot(registry, DescribeHttpCapabilities(authorization)));
            app.MapPost("/_test/stop", (IHostApplicationLifetime lifetime) => { lifetime.StopApplication(); return Results.Ok(); });
        }
    }

    private const string Shell = """
        <!doctype html>
        <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width">
        <title>Epic MCP</title></head><body>
        <h1>Epic MCP</h1><form id="connect"><label>Access token <input id="token" type="password" autocomplete="off" required></label>
        <button>Connect</button></form><p id="status" role="status">Connect to view available capabilities.</p>
        <main id="modules"></main><script src="/shell.js"></script></body></html>
        """;

    private const string ShellScript = """
        const form = document.querySelector('#connect');
        form.addEventListener('submit', async event => {
          event.preventDefault();
          const token = document.querySelector('#token').value;
          const headers = { Authorization: 'Bearer ' + token, 'Content-Type': 'application/json' };
          const status = document.querySelector('#status');
          const response = await fetch('/api/capabilities', { headers });
          if (!response.ok) { status.textContent = 'Connection denied.'; return; }
          const capabilities = await response.json();
          status.textContent = capabilities.ready ? 'Ready' : 'Starting';
          const main = document.querySelector('#modules');
          main.replaceChildren();
          for (const name of capabilities.modules) {
            const section = document.createElement('section');
            const title = document.createElement('h2'); title.textContent = name; section.append(title);
            for (const action of capabilities.actions.filter(action =>
              name === 'prompt-assistance' ? action.startsWith('prompt.') :
              action.startsWith(name + '.'))) {
              const label = document.createElement('p'); label.textContent = action; section.append(label);
            }
            main.append(section);
          }
          if (capabilities.actions.includes('prompt.metrics.read')) {
            const panel = document.createElement('section'); main.append(panel);
            const asset = await fetch('/ui/prompt/efficiency.js', { headers });
            if (asset.ok) {
              // Authenticated module code runs only after capability discovery.
              const source = URL.createObjectURL(new Blob([await asset.text()], { type: 'text/javascript' }));
              try { (await import(source)).render(panel, headers); } finally { URL.revokeObjectURL(source); }
            }
          }
        });
        """;
}
