# Epic Workspace as a native MCP App in Codex Desktop

**Research date:** 2026-11-03  
**Target:** C# 14, .NET 11, `ModelContextProtocol` / `ModelContextProtocol.Extensions.Apps` 2.3.0, local STDIO registration `epic-alpha`  
**Evidence labels:** **Documented** = primary source; **Publicly reproduced** = behavior demonstrated by an official/reference implementation; **Supplied finding** = evidence you provided; **Inferred** = conclusion from documented facts; **Pending local verification** = only your installed Codex build can settle it.

## Executive summary

The implementation you already have is fundamentally the correct MCP Apps architecture. `workspace_open` should link to a `ui://` resource through `_meta.ui.resourceUri`; that resource should return one self-contained `text/html;profile=mcp-app` document; the View should establish the MCP Apps `ui/initialize` handshake with its host and then make app→server `tools/call` requests through that host. The C# SDK 2.3.0 has first-class, although explicitly experimental, support for exactly this model through `ModelContextProtocol.Extensions.Apps`, `[McpAppUi]`, `WithMcpApps()`, `McpApps.GetUiCapability`, and `McpUiResourceMeta`. citeturn262757view0turn262757view1

The critical finding is on the **Codex side**. OpenAI's current public documentation explicitly documents optional MCP UI as **rendered in ChatGPT**, while its Codex MCP documentation documents STDIO and Streamable HTTP tool connectivity but does **not** document Codex Desktop as an MCP Apps rendering host. The OpenAI quickstart is unusually explicit: it is for “ChatGPT and Codex, with optional UI in ChatGPT.” citeturn437802search0turn393492view0 Therefore, **native rendering of an arbitrary `ui://` MCP App from a plain `[mcp_servers.epic-alpha]` local STDIO registration in Codex Desktop is not established by public documentation as of 2026-11-03**. Your observed behavior—tool result and structured counts appear, but no app surface—is consistent with a Codex MCP client that consumes tools but does not implement the MCP Apps host path for that registration type. That is an **inference**, not proof.

This also changes the interpretation of the previous Findings setup. Your STDIO probe proved that Epic correctly negotiated the Apps extension, advertised the resource, and served the HTML when an Apps-capable client requested it. It did **not**, by itself, prove that Codex mounted that resource. The key test is whether the actual Codex connection advertises `extensions["io.modelcontextprotocol/ui"]` with the MCP App MIME type and subsequently issues `resources/read` for the advertised URI. The C# SDK describes that extension capability explicitly. citeturn262757view0turn497417search8

My recommended launch hierarchy is therefore:

| Path | Recommendation | User experience | Confidence |
|---|---|---|---|
| Plain `epic-alpha` STDIO in Codex Desktop | **Try first, but gate on one local capability test** | User asks/calls `workspace_open`; Codex should mount Workspace if its installed build is an Apps host | **Pending local verification** |
| Packaged local plugin in Codex Desktop | **Do not assume it fixes rendering** | Plugin installs/starts Epic locally; tool invocation remains native to Codex | **Documented for MCP/plugin loading; UI surface unverified** |
| ChatGPT MCP App | **Primary documented native UI path if Codex fails** | User invokes plugin in ChatGPT; iframe appears alongside conversation; fullscreen can be offered | **High** |
| Local browser MCP Apps host | **Best local fallback for source-code/privacy requirements** | `epic workspace` opens `http://127.0.0.1:<port>`; browser host connects to Epic and mounts the same View | **High, but requires a small host adapter** |

ChatGPT implements MCP Apps and documents iframe rendering, fullscreen-capable components, sidebar apps and conversation panels. A custom ChatGPT MCP connection normally requires a public HTTPS endpoint or Secure MCP Tunnel; ordinary ChatGPT custom MCP connections do not directly consume your current local STDIO registration. citeturn882139view0turn882139view1 A manually installed/local desktop plugin is a separate distribution path and is subject to eligibility and product rules; local MCP submissions to the public directory are restricted to approved partners. citeturn882139view2

## Client surfaces and launch architecture

### What the standards guarantee

**Documented.** MCP Apps defines an Apps-capable host, not a particular OpenAI product. A tool points at a `ui://` resource; the host obtains the resource, places the HTML in a sandboxed iframe, the View initiates `ui/initialize`, the host returns capabilities/context, and subsequent View requests such as `tools/call` are proxied to the MCP server. citeturn497417search0turn626175search8

The standardized display modes are `inline`, `fullscreen`, and `pip`. The View can support/request them, but the host determines what it actually offers. The C# SDK repeats that display mode is negotiated and host-owned. A **side panel** and **browser tab** are not standard MCP Apps display modes. citeturn497417search0turn262757view0

OpenAI adds ChatGPT-specific extensions for global sidebar apps, conversation panels, file viewers and other surfaces. A global sidebar entry can launch an MCP App fullscreen; a thread entrypoint opens in the conversation side panel. These are documented as **ChatGPT plugin extensions**, not portable MCP Apps functionality and not public Codex Desktop surface guarantees. citeturn882139view1

### Codex Desktop

**Documented.** Codex supports local STDIO MCP servers and Streamable HTTP servers. The same MCP configuration is shared among the ChatGPT desktop app's Codex host, Codex CLI and IDE extension. Configuration may live in `~/.codex/config.toml`, and STDIO entries specify `command`, `args`, environment and optionally `cwd`. citeturn393492view0turn492645view2

**Not documented.** The current public Codex MCP documentation does not say that a plain local STDIO server's MCP Apps resource is rendered as an inline iframe, fullscreen app, side panel or browser tab. In contrast, OpenAI's MCP UI guide explicitly says the component runs “inside an iframe in ChatGPT,” and the quickstart describes the UI portion as optional UI in ChatGPT. citeturn437802search1turn860440search2

That means the capability matrix should currently read:

| Codex path | MCP tools | `ui://` resource protocol | Inline iframe | Fullscreen | Side panel | Browser tab |
|---|---:|---:|---:|---:|---:|---:|
| Plain local STDIO | **Supported** | Server may expose it | **Unverified** | **Unverified** | **Not publicly documented** | **Not MCP Apps behavior** |
| Streamable HTTP | **Supported** | Server may expose it | **Unverified** | **Unverified** | **Not publicly documented** | **Not MCP Apps behavior** |
| Bundled/local Codex plugin | **Supported** | Plugin can bundle an MCP server | **Unverified** | **Unverified** | **No documented MCP-App Codex entrypoint** | **Not documented** |
| ChatGPT remote MCP/plugin | **Supported** | **Supported** | **Supported** | **Supported when offered by host** | **Supported via OpenAI extension** | External-link capability, not app rendering |

The distinction matters: packaging `epic-alpha` as a Codex plugin can improve installation, lifecycle, policy and discovery, but no public source I found says that packaging upgrades the Codex MCP connection into an MCP Apps renderer. Codex plugins can bundle MCP servers and lifecycle hooks, but OpenAI documents the richer UI entrypoint extensions under ChatGPT. citeturn860440search1turn882139view1

### Recommended topology

**Primary decision rule:** run the tiny native test described below against the actual installed Codex Desktop version.

If Codex advertises `io.modelcontextprotocol/ui`, reads the tiny resource and the View reaches `diag_ping`, keep the current architecture and make **native Codex MCP Apps** the primary path. The user experience is simply: enable `epic-alpha`, ask Codex to “Open Epic Workspace” or invoke `workspace_open`, and let the host render the resulting app. Do not add an HTTP server merely to solve a problem your Codex build already solves.

If Codex does **not** advertise the Apps extension or never requests the resource, stop investigating React, Mermaid, CSP and bundle size for the Codex path. The failure is upstream of all of them. For local development/product use, ship a **local browser-hosted MCP Apps launcher** as the fallback. For a first-class OpenAI conversational UI, add a **Streamable HTTP endpoint or Secure MCP Tunnel and use ChatGPT**, where MCP Apps rendering is documented. citeturn882139view0

A local browser host should not duplicate Workspace business logic. It acts only as an MCP Apps host:

```text
Browser
  └─ Epic Workspace View
       ↕ postMessage / MCP Apps
Local App Host
  ├─ sandbox + AppBridge
  └─ MCP client
       ↕ stdio
epic-mcp
  ├─ workspace_open
  ├─ workspace_model_get
  ├─ workspace_*_update
  └─ EF Core → SQLite
```

The official `ext-apps` repository includes a `basic-host` specifically for this architecture. It fetches tool metadata, reads the UI resource, uses a two-iframe sandbox, establishes `AppBridge`, and forwards App requests to an MCP server. Its stock example expects HTTP MCP, so an Epic production launcher would replace or wrap that client connection with a local STDIO MCP client. citeturn803904search0turn803904search1

## Why Workspace probably did not appear

Your supplied evidence removes several common server-side causes.

**Supplied finding:** `workspace_open` carries `_meta.ui.resourceUri = ui://epic/workspace/app.html`.  
**Supplied finding:** a direct client successfully performs `resources/read` and gets `text/html;profile=mcp-app`.  
**Supplied finding:** an `AppBridge` Edge harness renders the same published resource and successfully calls Epic to save an edit.

Those observations strongly imply that resource embedding, URI mapping, MIME type, JavaScript execution and the fundamental View→host→server contract can work.

The likely failure classes, in decreasing order, are:

1. **Codex did not advertise MCP Apps on this connection.** In that case Epic should degrade to text, and no resource should be mounted. The C# SDK's canonical test is `McpApps.GetUiCapability(server.ClientCapabilities)`. citeturn262757view0
2. **Codex advertised Apps but its tool ingestion path did not select/render the UI metadata.** `tools/list` can contain `_meta.ui.resourceUri` without the client ever reading the resource.
3. **Codex attempted `resources/read` but rejected the returned resource or metadata.** MIME, metadata shape, security policy or an implementation bug then become relevant.
4. **Codex mounted the iframe but the View failed before `ui/initialize`.**
5. **`ui/initialize` succeeded but Workspace failed later during its first `tools/call`.**
6. **Bundle size/render cost.** This is plausible only after resource fetch is observed. I found no OpenAI or MCP Apps primary source specifying a maximum HTML resource size. Therefore the 4.32 MB bundle is **not a documented violation**. Reducing it remains worthwhile for latency and fault isolation, but bundle size should not be blamed without timing evidence.

The MCP Apps SDK itself recommends single-file bundling because the default policy restricts external scripts/styles. citeturn262757view0 Your 0.92 MB Mermaid-stubbed build is therefore an excellent diagnostic variable: it isolates loading/parse cost without changing the protocol.

### Exact staged checks

First confirm Codex still sees the configured server:

```powershell
codex mcp list
codex mcp --help
```

`epic-alpha` should appear enabled. These commands are documented by OpenAI. citeturn492645view0

Then instrument Epic's **stderr** with one JSON line for each protocol milestone. Do not emit diagnostics on stdout; Microsoft's pinned lesson recommends stderr for STDIO observability. citeturn200081view0 Record at least:

```text
mcp.client.connected
mcp.ui.capability
mcp.tools.list
mcp.tool.call workspace_open
mcp.resources.list
mcp.resource.read ui://epic/workspace/app.html
workspace.tool.call workspace_model_get
workspace.tool.call workspace_*_update
```

For an older/legacy initialization connection, a diagnostic client can deliberately send:

```json
{
  "jsonrpc": "2.0",
  "id": 1,
  "method": "initialize",
  "params": {
    "protocolVersion": "2025-11-25",
    "clientInfo": {
      "name": "epic-ui-probe",
      "version": "1.0"
    },
    "capabilities": {
      "extensions": {
        "io.modelcontextprotocol/ui": {
          "mimeTypes": [
            "text/html;profile=mcp-app"
          ]
        }
      }
    }
  }
}
```

After the response:

```json
{"jsonrpc":"2.0","method":"notifications/initialized"}
```

then:

```json
{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}
```

Pass condition:

```json
{
  "name": "workspace_open",
  "_meta": {
    "ui": {
      "resourceUri": "ui://epic/workspace/app.html"
    }
  }
}
```

Then call:

```json
{
  "jsonrpc": "2.0",
  "id": 3,
  "method": "tools/call",
  "params": {
    "name": "workspace_open",
    "arguments": {}
  }
}
```

and separately:

```json
{
  "jsonrpc": "2.0",
  "id": 4,
  "method": "resources/read",
  "params": {
    "uri": "ui://epic/workspace/app.html"
  }
}
```

The latter must return a content item whose `mimeType` is exactly:

```text
text/html;profile=mcp-app
```

This legacy probe is deliberately a **server-contract control**, not an emulation of current Codex. C# SDK 2.x also supports MCP `2026-07-28`, where client capabilities are request-scoped and there is no initialization session; the SDK warns not to infer current capabilities from an earlier request in that mode. citeturn390788search5turn497417search12 Therefore capture the actual protocol revision from Codex logs rather than assuming Codex uses the probe revision.

Interpret the live Codex evidence as follows:

| Last observed stage | Interpretation |
|---|---|
| No Epic process | registration/startup problem |
| Epic starts, no Apps capability | Codex connection is not an Apps-capable host; UI cannot launch on this path |
| Apps capability, no `workspace_open` | invocation/tool-selection issue |
| `workspace_open`, no `resources/read` | host knows about the tool but does not initiate UI resource rendering |
| `resources/read`, no visible UI | host resource validation, sandbox or mount failure |
| UI visible, no first View tool call | iframe mounted; investigate `ui/initialize` / bridge |
| first View tool call succeeds | bridge and host proxy work; failure is Workspace application logic |
| edit call commits but reopen is stale | persistence/cache/reload bug in Epic/Workspace, not MCP Apps launch |

There is one observability boundary worth making explicit: `ui/initialize` occurs **between the iframe and host**, not between host and Epic. Epic cannot directly log it. The strongest server-visible proxy is an app-only `diag_ping` called immediately after `app.connect()` resolves. If `diag_ping` reaches Epic, iframe execution, `ui/initialize`, host response and tool proxying have all succeeded. To distinguish “iframe did not mount” from “iframe mounted but initialize failed,” you need Codex's own UI diagnostics/devtools; whether your installed Codex build exposes those is **pending local verification**.

## Minimal diagnostic application

The C# SDK 2.3.0 is suitable for this probe. `ModelContextProtocol` 2.3.0 supports STDIO, and `ModelContextProtocol.Extensions.Apps` 2.3.0 provides the Apps extension. The Apps APIs are marked experimental under diagnostic `MCPEXP003`. citeturn390788search1turn262757view1

The following is **source-verified against the 2.3.0 API/documentation, but not compiled or executed in this research environment**; this environment does not have `dotnet` installed.

`Epic.UiDiagnostic.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>14</LangVersion>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <NoWarn>$(NoWarn);MCPEXP003</NoWarn>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="ModelContextProtocol"
                      Version="2.3.0" />
    <PackageReference Include="ModelContextProtocol.Extensions.Apps"
                      Version="2.3.0" />
    <PackageReference Include="Microsoft.Extensions.Hosting"
                      Version="10.0.13" />
  </ItemGroup>
</Project>
```

Pinning `<LangVersion>14</LangVersion>` is intentional: .NET 11 defaults to C# 15, while your requested stack is C# 14. citeturn390788search7

`Program.cs`:

```csharp
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

var builder = Host.CreateApplicationBuilder(args);

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<DiagnosticTools>()
    .WithResources<DiagnosticResources>()
    .WithMcpApps();

await builder.Build().RunAsync();

[McpServerToolType]
internal static class DiagnosticTools
{
    [McpServerTool(Name = "diag_open")]
    [Description("Open the minimal Epic MCP Apps diagnostic.")]
    [McpAppUi(ResourceUri = DiagnosticResources.Uri)]
    public static string Open()
        => "Diagnostic UI requested. If this host cannot render MCP Apps, this text is the fallback.";

    [McpServerTool(Name = "diag_ping")]
    [Description("App-only probe called after the View bridge initializes.")]
    [McpAppUi(
        ResourceUri = DiagnosticResources.Uri,
        Visibility = [McpUiToolVisibility.App])]
    public static string Ping()
    {
        Console.Error.WriteLine(
            """{"event":"diag_ping","result":"pong"}""");

        return "pong";
    }
}

[McpServerResourceType]
internal static class DiagnosticResources
{
    public const string Uri = "ui://epic/diagnostic/v1.html";

    [McpServerResource(
        UriTemplate = Uri,
        Name = "Epic MCP Apps Diagnostic",
        MimeType = "text/html;profile=mcp-app")]
    public static TextResourceContents Read()
    {
        Console.Error.WriteLine(
            """{"event":"resource_read","uri":"ui://epic/diagnostic/v1.html"}""");

        return new TextResourceContents
        {
            Uri = Uri,
            MimeType = McpApps.HtmlMimeType,
            Text = Html
        };
    }

    private const string Html = """
<!doctype html>
<html>
<head>
<meta charset="utf-8">
<title>Epic MCP App Diagnostic</title>
<style>
  body {
    font: 14px system-ui, sans-serif;
    background: var(--color-background-primary, white);
    color: var(--color-text-primary, black);
    padding: 16px;
  }
</style>
</head>
<body>
  <h1>Epic MCP App Diagnostic</h1>
  <p id="stage">iframe JavaScript executing</p>
  <button id="ping">Call diag_ping</button>
  <pre id="result"></pre>

  <!-- Replace this small inline bridge probe with the bundled
       @modelcontextprotocol/ext-apps App in the production test build. -->
  <script>
    const stage = document.getElementById("stage");
    const result = document.getElementById("result");
    let nextId = 1;
    const waiting = new Map();

    window.addEventListener("message", event => {
      // Production code must additionally validate the expected source.
      if (event.source !== window.parent) return;

      const m = event.data;
      if (!m || m.jsonrpc !== "2.0") return;

      if (m.id && waiting.has(m.id)) {
        const { resolve, reject } = waiting.get(m.id);
        waiting.delete(m.id);
        m.error ? reject(m.error) : resolve(m.result);
      }
    });

    function request(method, params) {
      const id = nextId++;
      return new Promise((resolve, reject) => {
        waiting.set(id, { resolve, reject });
        window.parent.postMessage(
          { jsonrpc: "2.0", id, method, params },
          "*"
        );
      });
    }

    async function initialize() {
      const r = await request("ui/initialize", {
        protocolVersion: "2026-01-26",
        appInfo: {
          name: "epic-ui-diagnostic",
          version: "1.0.0"
        },
        appCapabilities: {}
      });

      window.parent.postMessage({
        jsonrpc: "2.0",
        method: "ui/notifications/initialized"
      }, "*");

      stage.textContent = "ui/initialize succeeded";

      const pong = await request("tools/call", {
        name: "diag_ping",
        arguments: {}
      });

      result.textContent = JSON.stringify(pong, null, 2);
    }

    document.getElementById("ping")
      .addEventListener("click", initialize);
  </script>
</body>
</html>
""";
}
```

The raw JSON-RPC View code above follows the MCP Apps specification's documented ability to use `postMessage` without an SDK. For production Workspace, keep your existing SDK-based `useApp` implementation; the official SDK's `PostMessageTransport` validates `event.source`, and `App.connect()` implements the handshake correctly. citeturn626175search7turn497417search2

An even stronger diagnostic build should bundle the official View library:

```ts
import { App } from "@modelcontextprotocol/ext-apps";
import { PostMessageTransport } from
  "@modelcontextprotocol/ext-apps/message-transport";

const app = new App(
  { name: "epic-diagnostic", version: "1.0.0" },
  {}
);

app.ontoolresult = result => {
  console.log("initial tool result", result);
};

const transport =
  new PostMessageTransport(window.parent, window.parent);

await app.connect(transport);

const pong = await app.callServerTool({
  name: "diag_ping",
  arguments: {}
});

document.querySelector("#result")!.textContent =
  JSON.stringify(pong, null, 2);
```

The official quickstart specifically recommends registering handlers **before** connecting so the View cannot miss the initial tool result. citeturn626175search1

Build and register:

```powershell
dotnet restore
dotnet build -c Release

codex mcp add epic-ui-diag -- `
  dotnet .\bin\Release\net11.0\Epic.UiDiagnostic.dll

codex mcp list
```

Expected:

```text
epic-ui-diag   enabled
```

Then open a **new Codex Desktop thread** after restarting/reconnecting the MCP server and ask:

```text
Call diag_open from epic-ui-diag.
```

Interpretation is decisive:

- text only + no `resource_read`: Codex is not taking the MCP Apps rendering path.
- `resource_read` appears but no UI: Codex attempted the path; investigate host rendering.
- diagnostic UI appears: native Apps support exists in this Codex build.
- `diag_ping` appears on stderr: full iframe → `ui/initialize` → host → MCP tool round trip works.

### Official reference-host control

Because the official `basic-host` expects HTTP MCP URLs, use it as the independent Apps-rendering control after exposing the diagnostic server temporarily through a development Streamable HTTP endpoint:

```bash
git clone https://github.com/modelcontextprotocol/ext-apps.git
cd ext-apps
npm install
cd examples/basic-host

SERVERS='["http://localhost:3001/mcp"]' npm run start
```

Open:

```text
http://localhost:8080
```

Select the diagnostic server, choose `diag_open`, and call it. The reference host logs host initialization and App-to-host requests with a `[HOST]` prefix and renders through a sandboxed double-iframe architecture. citeturn803904search0turn803904search2

This gives a clean matrix:

```text
reference host fails + Codex fails
    => server/View problem

reference host passes + Codex never resources/read
    => Codex capability/surface problem

reference host passes + Codex resources/read but no ping
    => Codex iframe/App-bridge path problem

both pass
    => Workspace-specific bundle/application problem
```

## Epic Workspace implementation and security

### Recommended resource contract

Keep a stable semantic URI only if its bytes can legitimately change under that contract:

```text
ui://epic/workspace/app.html
```

For release diagnostics, I would instead version the deployable UI:

```text
ui://epic/workspace/v43/app.html
```

and make `workspace_open` point at the version packaged with that server release. This prevents a host/resource cache from silently serving an old HTML asset under a reused URI. The distinction you already make between URI identity, serving build and content hash is sound.

C# registration should use the Apps extension rather than manually constructing `_meta` where practical:

```csharp
[McpServerToolType]
internal sealed class WorkspaceTools
{
    [McpServerTool(Name = "workspace_open")]
    [Description("Open Epic Workspace.")]
    [McpAppUi(ResourceUri = WorkspaceResource.Uri)]
    public WorkspaceOpenResult Open()
        => new(/* compact model counts and current workspace identity */);
}
```

and:

```csharp
services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<WorkspaceTools>()
    .WithResources<WorkspaceResource>()
    .WithMcpApps();
```

Those APIs are documented by the C# SDK. citeturn812057search0turn812057search1

Preserve a text fallback. OpenAI explicitly recommends that UI-enhanced tools still work when no component is rendered, and MCP Apps calls this progressive enhancement. citeturn234692search0turn497417search0

For example:

```text
Epic Workspace is available.
Contexts: 7
Concepts: 42
Relationships: 31

This client did not render the interactive Workspace.
Use workspace_model_get and workspace_* tools directly,
or run `epic workspace` to open the local Workspace host.
```

### View lifecycle

Workspace should treat its MCP App instance as a host-controlled view, not as an independent SPA server.

```text
mount
  -> install all handlers
  -> app.connect()
       -> ui/initialize
       -> host capabilities/context
  -> consume initial workspace_open result
  -> workspace_model_get
  -> render
  -> user edit
  -> workspace_*_update
  -> authoritative server response
  -> update React state
unmount
  -> handle teardown
  -> cancel local work
  -> release Mermaid/render resources
```

MCP Apps defines teardown explicitly, and the standard permits Views to call server tools only through the host. citeturn497417search0turn626175search4

EF Core/SQLite remain server-side. Reopening the View should perform a fresh model read; do not use iframe/localStorage persistence as the authoritative state. That preserves the architecture you described: **React presentation state is disposable; Epic SQLite is durable state**.

### CSP and sandbox

With a self-contained HTML resource and no external network calls, use the most restrictive resource metadata possible:

```json
{
  "ui": {
    "csp": {
      "connectDomains": [],
      "resourceDomains": [],
      "frameDomains": []
    },
    "permissions": {}
  }
}
```

MCP Apps requires network origins to be declared in resource CSP metadata. Apps run in sandboxed iframes, and undeclared external connections are blocked by the host. citeturn497417search3turn497417search4

Do not request clipboard access unless Workspace actually needs it. Resource permission declarations are requests, not grants; supported permission categories include camera, microphone, geolocation and clipboard write. citeturn497417search6

For message handling, rely on the official `PostMessageTransport` where possible. It validates `event.source` against the parent or iframe window. Do not implement a handler that accepts arbitrary `window` messages. citeturn497417search2

Tool visibility is **not authorization**. Use app-only visibility for UI helper operations to keep them out of the model tool catalogue:

```csharp
[McpAppUi(
    ResourceUri = WorkspaceResource.Uri,
    Visibility = [McpUiToolVisibility.App])]
```

but still enforce repository scope, allowed mutations and every domain invariant in the C# application layer. The SDK describes visibility only as which principal can invoke/discover the tool; Microsoft's pinned baseline separately requires authorization and input validation. citeturn262757view0turn200081view0

### Bundle size and Mermaid

No authoritative OpenAI/MCP Apps source I found publishes a maximum HTML resource byte size, so neither 4.32 MB nor 1.53 MB can be classified as invalid.

Treat these as performance experiments:

```text
T0 tool result received
T1 resources/read requested
T2 resources/read completed
T3 iframe JS first executes
T4 ui/initialize completes
T5 React first usable render
T6 workspace_model_get completes
T7 first diagram becomes interactive
```

Record resource bytes, compressed/uncompressed representation where relevant, JS parse/compile time, React mount time and Mermaid render time.

The 0.92 MB build with Mermaid removed should be your **second diagnostic**, after the tiny app. If the tiny app renders in Codex and 0.92 MB renders but 4.32 MB does not, then bundle/load cost becomes credible. If even the tiny app never causes `resources/read`, Mermaid is irrelevant.

For production, keep the main Workspace shell small and load diagram support only when the model diagram page is opened **if the host/CSP packaging approach permits it**. A safer portable alternative is to split the diagram into a second MCP App resource/tool or ship a reduced Mermaid build containing only the class-diagram functionality. External lazy-loaded JS requires `resourceDomains` and therefore weakens the self-contained/no-network deployment model. MCP Apps recommends single-file bundling for production. citeturn262757view0turn626175search6

## Delivery plan, verification and traceability

Use the following requirements and acceptance-test IDs bidirectionally.

| Requirement | Acceptance test |
|---|---|
| **R-UI-01** Apps capability must be detected, never assumed | **AT-UI-01** inspect actual Codex capability exchange |
| **R-UI-02** `workspace_open` advertises the registered UI URI | **AT-UI-02** assert `tools/list` metadata |
| **R-UI-03** resource is exact MCP App MIME | **AT-UI-03** `resources/read` assertion |
| **R-UI-04** View must complete Apps initialization | **AT-UI-04** immediate app-only `diag_ping` |
| **R-UI-05** headless clients retain useful behavior | **AT-UI-05** connection without UI extension gets text result |
| **R-DATA-01** edits persist only through Epic server | **AT-DATA-01** edit → close → reopen → fresh tool read |
| **R-SEC-01** View has no undeclared network access | **AT-SEC-01** CSP negative fetch test |
| **R-SEC-02** app-only visibility is not treated as auth | **AT-SEC-02** direct unauthorized mutation rejected |
| **R-REL-01** disconnect/cancellation does not imply rollback | **AT-REL-01** lose mutation response, reconcile durable result |
| **R-OPS-01** STDIO diagnostics never contaminate stdout | **AT-OPS-01** MCP wire test with tracing enabled |
| **R-PERF-01** UI size decisions are measurement-driven | **AT-PERF-01** tiny / 0.92 MB / 4.32 MB timing comparison |

Implementation order:

1. **Add protocol instrumentation without changing Workspace behavior.** Log actual client protocol revision, Apps capability result, UI MIME acceptance, `workspace_open`, and UI resource reads to stderr. **Acceptance:** AT-UI-01 through AT-UI-03. **Rollback:** remove instrumentation only; no contract changes.
2. **Publish the tiny diagnostic beside Workspace.** Do not modify the main bundle. **Acceptance:** `diag_ping` proves the complete native path. **Rollback:** remove diagnostic tool/resource.
3. **Run the diagnostic in the real `epic-alpha` Codex registration.** If Codex never reads the resource, record the installed Codex version and classify native rendering as unsupported for that tested configuration. Do not rewrite Workspace.
4. **If the diagnostic succeeds, test the 0.92 MB Workspace build.** **Acceptance:** resource read, iframe visible, initial `workspace_model_get` succeeds.
5. **Reintroduce Mermaid.** Record T0–T7 measurements for both bundles. **Acceptance:** no material launch regression; set a project target only after measurements exist.
6. **Verify mutations.** Change a harmless model field, confirm the update tool response, close the app surface, reopen it, force a new model snapshot, and compare the server value. **Acceptance:** AT-DATA-01.
7. **If native Codex fails AT-UI-01 or AT-UI-02, ship the local browser launcher.** The launcher starts/attaches to Epic, hosts the sandbox, and opens one loopback URL. **Rollback:** disable the launcher command; existing MCP tools remain unaffected.
8. **Optionally add ChatGPT transport.** Add Streamable HTTP or Secure MCP Tunnel without moving EF/SQLite ownership out of Epic. ChatGPT then supplies the documented iframe/fullscreen/sidebar surfaces. citeturn882139view0turn882139view1

The final acceptance test is:

```text
AT-E2E-01

Given:
  published Epic build
  production-equivalent SQLite database
  chosen client/host
  no pre-existing browser/view instance

When:
  1. Launch Epic Workspace through the chosen entrypoint.
  2. Wait for a fresh workspace_model_get.
  3. Open one bounded-context/concept record.
  4. Change a deterministic editable field from value A to B.
  5. Save.
  6. Verify the mutation tool returns B.
  7. Close/unmount Workspace.
  8. Reopen Workspace through the same entrypoint.
  9. Force a fresh server snapshot; do not restore cached React state.

Then:
  Workspace displays B.

And:
  an independent server-side/read-only verification sees B
  in the SQLite-backed model.

And:
  stderr shows two distinct View launches/read cycles
  but only one committed logical edit.
```

For a restart-strength variant, terminate the Epic process after step 6 and before step 8. Codex or the browser launcher must start a new process, and the reopened value must still be B.

### Microsoft pinned-baseline traceability

The requested pinned revision is indeed the revision opened for this research, not `main`. Its actionable guidance includes user control/security, focused tools, capability negotiation, standardized errors, stderr observability, cancellation, comprehensive unit/integration/E2E tests and outcome-aware retry handling. citeturn879245view0turn200081view0turn200081view2

| Pinned recommendation | Epic response | Verification |
|---|---|---|
| User consent/control | host approval remains host-owned; server separately authorizes mutations | AT-SEC-02 |
| Data privacy | View receives only required model data; secrets remain server-side | security tests |
| Tool safety | small read/write tools; mutation intent explicit | tool schema tests |
| Tool permission control | app-only visibility for UI helpers; server authorization remains authoritative | AT-SEC-02 |
| Parameter validation | validate all mutation DTOs server-side | application/integration tests |
| Capability negotiation | `McpApps.GetUiCapability`, never infer rendering from metadata alone | AT-UI-01 |
| Focused tools | separate open/read/update tools | tool catalogue review |
| Error handling | distinguish protocol failure, tool failure and persistence failure | wire + integration tests |
| Observability | structured stderr for STDIO; no stdout diagnostics | AT-OPS-01 |
| Cancellation | pass cancellation through reads/writes; do not call it rollback | cancellation integration test |
| Unit/integration/E2E testing | domain tests + real MCP client + real host | full verification matrix |
| Safe retries | stable operation key for effectful operations that need retry safety; reconcile uncertain result | AT-REL-01 |

The reliability companion specifically warns that a lost response does not imply that an action failed and recommends durable operation keys plus reconciliation rather than blind repetition. citeturn879245view1 That applies to Workspace mutations if they are retried automatically; cancellation itself must never be interpreted as proof that SQLite did not commit.

## Open decisions and smallest experiments

The most important unresolved question is only a few minutes of protocol evidence:

**Does the installed Codex Desktop connection to `epic-alpha` advertise `io.modelcontextprotocol/ui`?** Instrument `McpApps.GetUiCapability` for the actual `workspace_open` request and record the protocol version/capability result. If absent, native Codex MCP Apps is ruled out for that configuration. If present, continue.

Second: **does Codex issue `resources/read` after `workspace_open`?** One stderr log at the resource handler settles this. If no, the failure is host-side before resource loading. If yes, proceed to the tiny diagnostic.

Third: **can the tiny app reach `diag_ping`?** If yes, the entire native launch stack works and Workspace itself is the remaining variable. If no despite `resources/read`, the failure is host iframe/App initialization.

Fourth: **does bundle size matter?** Compare tiny diagnostic, 0.92 MB no-Mermaid build, and 4.32 MB production bundle while recording T0–T7. Do not optimize Mermaid before this comparison.

Fifth: **does packaging as a Codex plugin change UI capability negotiation?** Install the same diagnostic server once as a plain `mcp_servers` entry and once as a manually installed local plugin. Compare the actual UI extension capability and resource-read behavior. Public documentation does not establish that they differ, so this is the smallest decisive experiment. Codex does document plugin-bundled MCP servers and local lifecycle handling. citeturn860440search1

If the first experiment is negative, the recommended product decision is **browser-hosted MCP Apps for the local Epic workflow, plus optional ChatGPT MCP Apps when a documented OpenAI-native UI is required**. If the first three experiments are positive, preserve the current native `epic-alpha` architecture and treat Codex Desktop as the primary host for the exact tested version/platform; record that support as **locally reproduced**, not as a generally documented Codex capability.