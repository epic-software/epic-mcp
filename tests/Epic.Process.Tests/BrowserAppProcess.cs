using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChildProcess = System.Diagnostics.Process;

namespace Epic.Process.Tests;

/// <summary>
/// Exercises the real browser bridge and its child host without opening a desktop browser.
/// </summary>
internal sealed class BrowserAppProcess(ChildProcess process, HttpClient http, Uri origin, string bridgeToken, Task<string> errors) : IAsyncDisposable
{
    /// <summary>
    /// Starts the Workspace launcher against the prepared package and one explicit workspace policy.
    /// </summary>
    /// <param name="database">The migrated test database.</param>
    /// <param name="allowedWorkspaces">The exact allowlist, including an empty value that permits none.</param>
    /// <param name="cancellationToken">Cancels startup and bridge initialization.</param>
    /// <returns>The owned launcher after its authenticated bridge page is available.</returns>
    internal static async Task<BrowserAppProcess> StartAsync(string database, string allowedWorkspaces, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = Path.Combine(ServerProcess.Repository, "src", "web-app"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("start-workspace.mjs");
        start.ArgumentList.Add(Path.Combine(ServerProcess.PublishRoot, "Epic.Mcp.Host.dll"));
        start.Environment["EPIC_DATABASE"] = database;
        start.Environment["MCP_ALLOWED_WORKSPACES"] = allowedWorkspaces;
        start.Environment["MCP_MODULES"] = "workspace";
        start.Environment["EPIC_BROWSER_PORT"] = "";
        start.Environment.Remove("EPIC_ADO_PAT");
        start.Environment.Remove("EPIC_GITHUB_TOKEN");
        ChildProcess process = ChildProcess.Start(start) ?? throw new InvalidOperationException("The browser launcher did not start.");
        Task<string> errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync(deadline.Token)) is not null)
            {
                const string Prefix = "Epic workspace: ";
                if (!line.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var url = new Uri(line[Prefix.Length..]);
                var origin = new Uri(url.GetLeftPart(UriPartial.Authority));
                string html = await http.GetStringAsync(url, deadline.Token);
                string bridgeToken = Regex.Match(html, "data-bridge-token=\"(?<token>[a-f0-9]+)\"").Groups["token"].Value;
                if (bridgeToken.Length == 0)
                {
                    throw new InvalidOperationException("The launcher page did not expose its test bridge.");
                }

                return new BrowserAppProcess(process, http, origin, bridgeToken, errors);
            }

            throw new InvalidOperationException("The browser launcher stopped before becoming ready: " + await errors);
        }
        catch
        {
            http.Dispose();
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            await process.WaitForExitAsync(CancellationToken.None);
            await errors;
            process.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Uses the same authenticated bridge request as the browser host.
    /// </summary>
    /// <param name="name">An app-visible tool name.</param>
    /// <param name="arguments">The caller's tool arguments.</param>
    /// <param name="cancellationToken">Cancels the bridge request.</param>
    /// <returns>A detached protocol result for assertions in the calling test.</returns>
    internal async Task<JsonElement> CallToolAsync(string name, object arguments, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(origin, "/tool"))
        {
            Content = JsonContent.Create(new { name, arguments })
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("Origin", origin.GetLeftPart(UriPartial.Authority));
        request.Headers.Add("X-Epic-Bridge", bridgeToken);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using JsonDocument result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);
        return result.RootElement.Clone();
    }

    /// <summary>
    /// Stops the owned launcher and child host after draining their diagnostics.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        http.Dispose();
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
        }

        await process.WaitForExitAsync(CancellationToken.None);
        await errors;
        process.Dispose();
    }
}
