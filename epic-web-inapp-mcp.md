# Epic Workspace as a native in-app MCP resource

**Research date:** November 3, 2026. Project-specific facts about the existing Workspace SPA come from the architecture description you supplied and were not independently inspected. Framework and protocol behavior below was checked against current MCP Apps specifications, the official MCP C# SDK documentation and package metadata, and OpenAI’s current MCP Apps guidance.

## Recommended design

Implement Workspace as an **MCP App**, not as a conventional web site embedded by URL and not as a generic MCP text resource. MCP Apps is now the standardized extension for HTML interfaces delivered by MCP servers: the server exposes an HTML resource under a `ui://` URI with MIME type `text/html;profile=mcp-app`, a tool associates itself with that resource through `_meta.ui.resourceUri`, and the host renders the HTML in a sandboxed iframe. The iframe then communicates with the originating MCP server through the host-managed MCP Apps bridge. citeturn828619search1turn929758search4

For Epic, I recommend this topology:

```text
                         MCP Host
                 ┌──────────────────────┐
                 │ Conversation / Model │
                 │                      │
                 │ sandboxed MCP App    │
                 │ ┌──────────────────┐ │
                 │ │ Workspace React  │ │
                 │ │ 19 SPA           │ │
                 │ └────────┬─────────┘ │
                 │          │ ui/*       │
                 │          │ bridge     │
                 └──────────┼────────────┘
                            │
                       MCP tools/read
                            │
               ┌────────────▼────────────┐
               │       Epic MCP          │
               │                         │
               │ Workspace MCP adapter   │
               │        │                │
               │ Workspace application   │
               │        │                │
               │ persistence adapter     │
               │        │                │
               │      SQLite             │
               └─────────────────────────┘
```

The important change is that the React application should **stop treating `/api` as its application boundary**. MCP App HTML has no same-origin application server; it executes in a host-controlled sandbox. The MCP Apps documentation explicitly describes the iframe as having no same-origin server and requires declared CSP/CORS configuration when it performs direct network requests. citeturn273077search1turn273077search3

Therefore, replace:

```text
React
  -> fetch("/api/model")
  -> Node API
  -> node:sqlite
```

with:

```text
React
  -> WorkspaceGateway
  -> app.callServerTool(...)
  -> Epic MCP tool
  -> C# application service
  -> SQLite repository
```

This is the smallest architecture that is genuinely **native MCP App**, works without a second local HTTP process, keeps authorization and repository access on the MCP-server side, and works for both stdio and remote MCP transports because the View never directly connects to the server. MCP Apps specifies that View-to-server tool calls are proxied by the host. citeturn845409search0turn845409search5

I would retain almost all of the existing Workspace React code. The primary replacements are the browser data adapter, theme/storage assumptions, build output, and entry-point initialization.

### Smallest useful vertical slice

Implement the first slice as:

```text
workspace_open
      │
      ├── returns text fallback + compact structured state
      │
      └── _meta.ui.resourceUri
                 │
                 ▼
        ui://epic/workspace/app.html
                 │
                 ▼
          React Workspace
                 │
       workspace_model_get
                 │
          application service
                 │
             SQLite
```

Then add the editing operations one at a time behind app-only tools.

I would **not** initially port the browser Review fixtures into database persistence. The existing Review area intentionally has in-memory semantics; preserve those semantics until the Findings module is deliberately integrated. Likewise, bundled workflow/scenario JSON can remain part of the UI bundle. This gives you one persistent data path—the Domain model—and two deliberately ephemeral/static paths, matching the current application rather than accidentally changing behavior.

## Server and solution architecture

The React application should become an asset owned by an Epic module rather than by the host executable.

A clean layout is:

```text
Epic.slnx

src/
  Epic.Mcp/
  Epic.Mcp.Host/

  Epic.Labs.Workspace/
    Module/
      WorkspaceModule.cs

    Application/
      IWorkspaceModelService.cs
      WorkspaceModelService.cs

    Persistence/
      WorkspaceDbContext.cs
      ...
      
    Mcp/
      WorkspaceTools.cs
      WorkspaceResources.cs

    Ui/
      package.json
      vite.config.ts
      src/
        main.tsx
        App.tsx
        mcp/
          McpAppProvider.tsx
          WorkspaceGateway.ts
        components/
        domain/
        data/
      dist/
        workspace.html

tests/
  Epic.Labs.Workspace.Tests/
  Epic.Labs.Workspace.IntegrationTests/
  Epic.Mcp.Host.ArchitectureTests/
```

`Ui/dist/workspace.html` should be an embedded resource in the module assembly. The MCP resource handler reads that embedded file and returns it as text. This avoids depending on the host's current directory or deployment layout.

The official C# SDK currently provides MCP Apps through `ModelContextProtocol.Extensions.Apps`. In the 2.3 line, the extension remains marked experimental under diagnostic `MCPEXP003`; the official documentation requires suppressing or otherwise acknowledging that diagnostic when using these APIs. Version 2.3.0 of the Apps package is published and compatible with the main 2.3.0 SDK. citeturn825722view0turn641712search1

NuGet published `ModelContextProtocol` 2.3.1 on November 3, 2026, the research date, while 2.3.0 was released October 20. Because Epic already uses 2.3.0 and the Apps package behavior documented here exists in that line, I would **keep the whole MCP family on 2.3.0 for this implementation rather than adopt a same-day release opportunistically**. citeturn215419search0turn641712search3

Use:

```xml
<!-- Source-verified API/package choice; not compiled here. -->

<ItemGroup>
  <PackageReference Include="ModelContextProtocol"
                    Version="2.3.0" />
  <PackageReference Include="ModelContextProtocol.Extensions.Apps"
                    Version="2.3.0" />
</ItemGroup>

<PropertyGroup>
  <!-- Required while MCP Apps is experimental in the C# SDK. -->
  <NoWarn>$(NoWarn);MCPEXP003</NoWarn>
</PropertyGroup>
```

The C# SDK documentation confirms the recommended tool-side pattern is `[McpAppUi]` plus `.WithMcpApps()`. It also confirms that app-only tools can be hidden from the model with `McpUiToolVisibility.App`. citeturn825722view0

### Tool surface

Do not recreate HTTP semantics such as `/api/contexts/{id}/concepts/{id}` inside a single generic `workspace_request` tool. MCP tools are already an application boundary, and explicit contracts give better schema validation and authorization.

A reasonable first surface is:

| Tool | Visibility | Purpose |
|---|---|---|
| `workspace_open` | model + app | Launch Workspace and return a useful text summary |
| `workspace_model_get` | app | Load current Domain snapshot |
| `workspace_context_create` | app | Create bounded context |
| `workspace_context_update` | app | Edit bounded context |
| `workspace_concept_create` | app | Create concept |
| `workspace_concept_update` | app | Edit concept |
| `workspace_field_create/update/delete` | app | Field lifecycle |
| `workspace_member_create` | app | Existing combined member/containment transaction |
| `workspace_relationship_create/update/delete` | app | Relationship lifecycle |

App-only tool visibility is part of MCP Apps specifically so UI mechanics do not pollute the LLM-visible tool catalog. citeturn825722view0turn273077search17

Keep validation in the C# application/domain layer. The React app may duplicate rules for immediate feedback, but the UI is an untrusted client and must not become the authority for invariants such as same-context relationships, containment ownership, or acyclic containment.

### Launch tool

The UI URI is a stable application identifier rather than a physical path:

```csharp
// SOURCE-VERIFIED API SHAPE; illustrative project code.
// Not compiled or executed in this research.

using System.ComponentModel;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

internal static class WorkspaceUi
{
    public const string ResourceUri = "ui://epic/workspace/app.html";
}

[McpServerToolType]
internal sealed class WorkspaceTools
{
    private readonly IWorkspaceModelService _workspace;

    public WorkspaceTools(IWorkspaceModelService workspace)
        => _workspace = workspace;

    [McpServerTool(
        Name = "workspace_open",
        Title = "Open Epic Workspace")]
    [Description(
        "Opens the Epic domain-model workspace and summarizes its current model.")]
    [McpAppUi(
        ResourceUri = WorkspaceUi.ResourceUri,
        Visibility =
        [
            McpUiToolVisibility.Model,
            McpUiToolVisibility.App
        ])]
    public async Task<string> OpenAsync(
        CancellationToken cancellationToken)
    {
        var summary =
            await _workspace.GetSummaryAsync(cancellationToken);

        // This remains useful in MCP clients without Apps support.
        return
            $"Epic Workspace: {summary.ContextCount} bounded contexts, " +
            $"{summary.ConceptCount} concepts and " +
            $"{summary.RelationshipCount} relationships.";
    }

    [McpServerTool(
        Name = "workspace_model_get",
        Title = "Read Workspace model")]
    [Description("Returns the current Epic domain-model snapshot.")]
    [McpAppUi(
        ResourceUri = WorkspaceUi.ResourceUri,
        Visibility = [McpUiToolVisibility.App])]
    public Task<WorkspaceSnapshot> GetModelAsync(
        CancellationToken cancellationToken)
        => _workspace.GetSnapshotAsync(cancellationToken);
}
```

MCP Apps requires progressive degradation: a server should remain useful when the client does not support UI rendering. The C# SDK exposes `McpApps.GetUiCapability(server.ClientCapabilities)` for explicit capability detection. citeturn825722view0

For `workspace_open`, a textual summary is sufficient as the fallback. You therefore do not need to reject clients without MCP Apps.

## Building and serving the React View

MCP Apps UI resources have stricter requirements than normal MCP resources: the resource URI must use `ui://`, the content MIME type must be `text/html;profile=mcp-app`, and the resource must contain valid HTML supplied as text or a base64 blob. citeturn929758search4

### Produce one HTML artifact

The existing SPA probably emits an `index.html` plus hashed JavaScript and CSS assets. That is awkward for a UI resource because the browser does not have the ordinary web origin that Vite assumes.

Bundle the Workspace into **one HTML document containing its JavaScript and CSS**. The official C# SDK documentation explicitly recommends single-file bundling for production MCP Apps and specifically points to `vite-plugin-singlefile`; simple inline scripts/styles are also supported. citeturn825722view0

A proposed Vite configuration is:

```ts
// PROPOSED; not executed here.

import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import { viteSingleFile } from "vite-plugin-singlefile";

export default defineConfig({
  plugins: [
    react(),
    viteSingleFile(),
  ],

  build: {
    outDir: "dist",
    emptyOutDir: true,
    rollupOptions: {
      input: "index.html",
    },
  },
});
```

Your production result should therefore be:

```text
dist/
  index.html
```

rather than:

```text
dist/
  index.html
  assets/app-91c....js
  assets/app-a9e....css
  assets/mermaid-....js
```

The existing >500 kB Vite warning is not intrinsically an MCP protocol failure. It does, however, become more important because every host must fetch and instantiate this HTML resource. I would first ship the existing functionality and measure actual resource size and iframe startup time; optimization should follow measurements rather than the generic Vite chunk warning.

For Mermaid specifically, **bundle it** rather than loading it from a CDN. External scripts require `resourceDomains` CSP declarations, while an entirely self-contained bundle can operate under a far tighter resource policy. MCP Apps uses declared CSP metadata for network and resource origins. citeturn273077search1turn273077search10

### Embed the output in the C# module

```xml
<ItemGroup>
  <EmbeddedResource Include="Ui\dist\index.html"
                    LogicalName="Epic.Labs.Workspace.Ui.workspace.html" />
</ItemGroup>
```

Then expose it as the UI resource.

The ordinary C# MCP SDK supports fixed resources via `[McpServerResource]`; the current Apps integration has richer typed tool annotations than resource annotations. As of the researched 2.3 series, the SDK repository explicitly records that resource-side Apps metadata uses the programmatic `SetResourceUi` path rather than an `[McpAppResource]` equivalent. citeturn477783search5turn477783search1

The minimal resource itself can be attribute-defined:

```csharp
// SOURCE-VERIFIED resource API shape;
// proposed application implementation.

using System.ComponentModel;
using System.Reflection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

[McpServerResourceType]
internal static class WorkspaceResources
{
    [McpServerResource(
        UriTemplate = WorkspaceUi.ResourceUri,
        Name = "Epic Workspace",
        MimeType = McpApps.HtmlMimeType)]
    [Description("Interactive Epic domain modeling workspace.")]
    public static string GetWorkspace()
    {
        var assembly = typeof(WorkspaceResources).Assembly;

        using var stream = assembly.GetManifestResourceStream(
            "Epic.Labs.Workspace.Ui.workspace.html")
            ?? throw new InvalidOperationException(
                "Embedded Workspace UI was not found.");

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
```

`McpApps.HtmlMimeType` is documented as `text/html;profile=mcp-app`, and `McpApps.ExtensionId` is `io.modelcontextprotocol/ui`. citeturn825722view0

Register both resource and tools in the module:

```csharp
// PROPOSED; API pattern source-verified, not compiled here.

public void ConfigureMcp(IMcpServerBuilder builder)
{
    builder
        .WithTools<WorkspaceTools>()
        .WithResources<WorkspaceResources>()
        .WithMcpApps();
}
```

If you need CSP metadata on the resource—which you should once the final bundle requirements are known—configure the `McpServerResource` programmatically and call the SDK's typed `McpApps.SetResourceUi(...)` path. Do not attach CSP settings to the tool. MCP Apps defines CSP, permissions, domain, and border preference as **resource metadata**, while the tool metadata primarily associates a tool with a `resourceUri`. citeturn929758search6turn273077search19

Because the recommended first version performs no direct HTTP requests and bundles its assets, its CSP should need no `connectDomains` or external `resourceDomains`. Verify this against the generated HTML before declaring the final resource metadata.

## React integration and state

The official MCP Apps browser library supplies an `App` client and React integration. The `useApp` hook creates the MCP App instance, connects a `PostMessageTransport` to `window.parent`, and performs the initialization handshake. The hook deliberately avoids disconnect/reconnect behavior during React Strict Mode's development double-mount, so your existing React 19 Strict Mode entry does not need to be removed merely to use MCP Apps. citeturn273077search0turn273077search9

Install the browser-side Apps package in the Workspace UI project:

```bash
npm install @modelcontextprotocol/ext-apps
```

Pin the resulting version in your lockfile and validate that version against the host you actually select. The MCP Apps project states that its 1.x and 2.x wire formats remain compatible, while its 2.x JavaScript package changed the underlying base MCP SDK packaging. citeturn845409search7turn273077search23

Create a bridge at the application boundary rather than allowing components to call MCP directly.

```tsx
// PROPOSED; source-derived API, not executed.

import {
  createContext,
  useContext,
  type ReactNode,
} from "react";

import {
  useApp,
  useHostStyleVariables,
} from "@modelcontextprotocol/ext-apps/react";

import type { App } from "@modelcontextprotocol/ext-apps";

const McpContext = createContext<App | null>(null);

export function EpicMcpProvider(
  { children }: { children: ReactNode },
) {
  const { app, isConnected, error } = useApp({
    appInfo: {
      name: "epic-workspace",
      title: "Epic Workspace",
      version: "1.0.0",
    },
    capabilities: {
      displayModes: ["inline", "fullscreen"],
    },
    strict: true,
  });

  useHostStyleVariables(app);

  if (error) {
    return <WorkspaceStartupError error={error} />;
  }

  if (!isConnected || !app) {
    return <WorkspaceLoading />;
  }

  return (
    <McpContext.Provider value={app}>
      {children}
    </McpContext.Provider>
  );
}

export function useEpicMcp(): App {
  const value = useContext(McpContext);

  if (!value) {
    throw new Error("Epic MCP bridge is not initialized.");
  }

  return value;
}
```

The host/View lifecycle is normative enough to matter here: the View initiates `ui/initialize`, receives host capabilities/context, sends `ui/notifications/initialized`, and only then should it use host-bound operations such as tool calls. citeturn845409search0turn845409search2

The MCP Apps `strict` mode makes bridge misuse such as calling server tools before initialization throw rather than merely emit a warning; using it is a sensible development and test default. citeturn273077search9

### Replace `model-api.ts` with a port

Do **not** couple `useModel` to the MCP package. Keep the current hook dependent on an application-owned interface.

```ts
// PROPOSED.

export interface WorkspaceGateway {
  getModel(): Promise<ModelSnapshot>;

  createContext(
    request: CreateContextRequest,
  ): Promise<BoundedContext>;

  updateContext(
    request: UpdateContextRequest,
  ): Promise<BoundedContext>;

  createConcept(
    request: CreateConceptRequest,
  ): Promise<Concept>;

  // ...the remaining existing application operations.
}
```

The MCP adapter implements the port:

```ts
// PROPOSED; exact structured result projection
// must be verified against the ext-apps version selected locally.

import type { App } from "@modelcontextprotocol/ext-apps";

export class McpWorkspaceGateway
  implements WorkspaceGateway {

  public constructor(
    private readonly app: App,
  ) {}

  async getModel(): Promise<ModelSnapshot> {
    const result = await this.app.callServerTool({
      name: "workspace_model_get",
      arguments: {},
    });

    return parseModelSnapshot(result.structuredContent);
  }

  async createContext(
    request: CreateContextRequest,
  ): Promise<BoundedContext> {
    const result = await this.app.callServerTool({
      name: "workspace_context_create",
      arguments: request,
    });

    return parseBoundedContext(result.structuredContent);
  }
}
```

MCP Apps explicitly permits the View to call server tools, and tool results can carry `structuredContent` for UI consumption separately from model-visible textual content. citeturn845409search0

That gives the browser this dependency direction:

```text
components
    ↓
useModel
    ↓
WorkspaceGateway
    ↓
McpWorkspaceGateway
    ↓
MCP Apps App
```

instead of:

```text
components
    ↓
fetch("/api")
```

This lets most existing components, validation projections, Mermaid generation, routing, breadcrumbs, and feature state remain unchanged.

### Navigation

Hash routing is a good fit for this conversion because it does not require server-side routes.

Keep routes such as:

```text
#domain
#domain/context/...
#review
#review/findings/...
```

inside the iframe. Changing the fragment is client-side state and does not require the MCP resource server to resolve another URL.

Do not expect the host's browser history or host address bar to represent Workspace routes. The iframe owns that navigation.

### Theme

Remove the browser's current theme selection as the primary source of truth. MCP Apps hosts provide theme/context information and standardized CSS custom properties, and notify the View of host-context changes. citeturn825722view0turn273077search3

Map your Tailwind/CSS variables to host variables, with your current theme tokens as fallbacks:

```css
:root {
  --background:
    var(--color-background-primary, white);

  --foreground:
    var(--color-text-primary, black);
}
```

You may retain an in-app override for Workspace-only presentation, but do not assume `localStorage` is persistent or shared in the MCP Apps environment. The Apps security model describes the View as sandboxed from host DOM, cookies, and host storage. citeturn273077search3turn273077search8

### Review and bundled process content

Your three existing state categories map cleanly:

| Existing area | MCP App implementation | Reload semantics |
|---|---|---|
| Domain model | MCP tools → Epic persistence | Persistent |
| Review samples | React memory initialized from bundled fixture | Resets |
| Process/scenario docs | Bundled JSON | Immutable bundle |

This is preferable to prematurely creating MCP tools for fixture data.

One eventual exception is real Findings. When Review stops being a demo and starts displaying Findings owned by the Findings module, add a Review data port whose MCP adapter invokes the Findings module's tools. Do not give the Workspace module direct persistence access to another module's SQLite tables.

## Native-app behavior, security, and host limitations

A native MCP App is not an iframe with unrestricted access to the user's desktop. It is deliberately isolated.

The host renders the View in a sandboxed iframe, acts as the bridge to the MCP server, and controls supported display modes. Apps may support `inline`, `fullscreen`, and `pip`, but the host decides what it actually provides and whether a display-mode request is honored. citeturn273077search3turn825722view0

For Workspace, request:

```text
inline
fullscreen
```

and make the application usable inline, while treating fullscreen as the preferred modeling experience rather than a requirement.

The security boundary should therefore be:

```text
untrusted repository/model input
              │
              ▼
       Epic application layer
              │
       validates invariants
              │
              ▼
      structured MCP result
              │
              ▼
       sandboxed React View
```

Never return stored user strings as HTML fragments. React text rendering is appropriate. Mermaid deserves special attention because repository-derived names and descriptions may eventually contribute to diagram source: continue generating a structured Mermaid projection rather than injecting arbitrary HTML, and verify the Mermaid configuration does not enable unsafe HTML/link behavior.

The View should not directly access:

```text
file://
localhost Node API
SQLite
repository filesystem
Epic host process
host page DOM
```

It should obtain data by calling explicit MCP tools.

This also removes the existing local Node API's lack of an application login/session layer from the browser threat boundary. Authorization belongs at the MCP server/tool boundary. A compromised iframe still only gets the capabilities exposed by its app-visible tools.

For destructive operations, retain explicit tools rather than exposing a generic SQL/data endpoint. App-only visibility is **not authorization**; it controls which principal the MCP Apps protocol exposes the tool to, but your server must still enforce repository/workspace/user access on every invocation.

### Why not keep the Node server?

Keeping the current Node server and having the MCP App call:

```text
http://127.0.0.1:3000/api
```

is technically possible only with appropriate CSP and CORS configuration. MCP Apps requires network origins to be declared through `connectDomains`; APIs that rely on origin allowlists may also need the app's stable host-provided domain configuration. citeturn273077search1

I reject that as the primary design because it introduces:

```text
MCP Host
 + Epic server
 + Node server
 + browser CORS
 + browser CSP
 + local port lifecycle
```

where the MCP tool bridge already gives you the required RPC path.

Keep Node only for standalone Workspace development if it remains useful. The clean arrangement is two adapters behind the same `WorkspaceGateway`:

```text
                 WorkspaceGateway
                   /          \
                  /            \
        HttpWorkspaceGateway   McpWorkspaceGateway
         standalone dev           MCP App
```

Your components do not need to know which one is active.

### Why not ship separate JS files as MCP resources?

MCP resources can indeed be read from a View through `resources/read`; the Apps SDK exposes resource reads through the bridge. citeturn273077search7

That is useful for large data/media artifacts but unnecessarily complicates normal JavaScript module loading. A single-file application avoids custom loaders, relative-resource resolution, additional resource calls, and CSP exceptions. The official C# SDK's own recommendation is single-file HTML for production. citeturn825722view0

## Implementation and verification path

The implementation should be staged so that each step proves one contract before you port the next feature.

| Stage | Change | Acceptance condition |
|---|---|---|
| UI shell | Build React into one HTML artifact | HTML opens without missing JS/CSS assets |
| MCP resource | Register `ui://epic/workspace/app.html` | `resources/read` returns `text/html;profile=mcp-app` |
| Launch | Add `workspace_open` + `_meta.ui.resourceUri` | Compatible host renders Workspace |
| Bridge | Initialize `useApp` | View completes `ui/initialize` handshake |
| Read model | Add `workspace_model_get` | Domain page renders persistent snapshot |
| Mutations | Port existing `/api` operations one by one | Existing mutation tests pass through MCP adapter |
| Diagram | Bundle Mermaid | Diagram works with zero external resource origins |
| Review | Bundle current fixtures | Reload still resets sample state |
| Host integration | Run published Epic | UI, tools and persistence work through the actual host |

The Apps specification's reference lifecycle is:

```text
Host                         View                         Epic
 │                            │                            │
 │ render app resource       │                            │
 │───────────────────────────>│                            │
 │                            │                            │
 │      ui/initialize         │                            │
 │<───────────────────────────│                            │
 │ initialize result          │                            │
 │───────────────────────────>│                            │
 │                            │                            │
 │ ui/notifications/initialized                           │
 │<───────────────────────────│                            │
 │                            │                            │
 │   initial tool result      │                            │
 │───────────────────────────>│                            │
 │                            │                            │
 │                            │ tools/call                 │
 │<───────────────────────────│ workspace_model_get        │
 │                            │             ───────────────>│
 │                            │             model snapshot │
 │                            │             <──────────────│
 │       call result          │                            │
 │───────────────────────────>│                            │
```

That ordering follows the documented MCP Apps handshake and interactive-phase flow. citeturn845409search0turn845409search5

Use the MCP Apps reference host before testing a production client. The official Apps testing guidance provides a `basic-host` reference implementation specifically for rendering a tool-associated App inside a sandboxed iframe; it also identifies compatible real hosts as a separate interoperability test tier. citeturn273077search21

The verification matrix should be:

| Test | Unit | MCP wire | Reference host | Published real host |
|---|:---:|:---:|:---:|:---:|
| Resource URI/MIME |  | ✓ | ✓ | ✓ |
| Tool UI metadata |  | ✓ | ✓ | ✓ |
| Apps capability negotiation |  | ✓ | ✓ | ✓ |
| UI initialization |  |  | ✓ | ✓ |
| `workspace_model_get` | ✓ | ✓ | ✓ | ✓ |
| Model mutations | ✓ | ✓ | ✓ | ✓ |
| SQLite persistence | ✓ | ✓ |  | ✓ |
| Hash navigation | ✓ |  | ✓ | ✓ |
| Theme propagation |  |  | ✓ | ✓ |
| Mermaid rendering | ✓ |  | ✓ | ✓ |
| No external network dependencies |  |  | ✓ | ✓ |
| Review reload reset | ✓ |  | ✓ | ✓ |
| Non-Apps text fallback |  | ✓ |  | ✓ |
| Fullscreen request |  |  | ✓ | host-dependent |

For wire-level verification, assert at minimum that `resources/read` returns:

```json
{
  "contents": [
    {
      "uri": "ui://epic/workspace/app.html",
      "mimeType": "text/html;profile=mcp-app",
      "text": "<!doctype html>..."
    }
  ]
}
```

and that `tools/list` for `workspace_open` contains conceptually:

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

Those contracts follow the current MCP Apps specification. citeturn929758search4turn273077search18

For ChatGPT specifically, OpenAI's current guidance is to implement the MCP Apps standard first—`_meta.ui.resourceUri`, the standard `ui/*` bridge, and MCP tool calls—and use `window.openai` only for ChatGPT-specific capabilities that have no standard equivalent. OpenAI currently maps the standard bridge's `tools/call`, tool-input/result notifications, and `ui/message` to compatibility aliases but explicitly recommends the standards-first path for new applications. citeturn828619search5turn828619search6

That means **do not build this Workspace around `window.openai`**. If later you add a ChatGPT-only feature, isolate it behind a host capability adapter.

The following local checks resolve the remaining project assumptions with the least work:

1. Build the existing Workspace using a single-file Vite build and inspect `dist/index.html` for any residual `src=`, `href=`, dynamic imports, remote font URLs, or Mermaid CDN fetches.
2. Add `ModelContextProtocol.Extensions.Apps` 2.3.0 to the actual module and compile the `McpAppUi`, `WithMcpApps`, resource, and `SetResourceUi` calls with warnings-as-errors. The public APIs are source-verified here, but this proposal was **not compiled against Epic's solution**.
3. Render only `workspace_open` in the MCP Apps reference host before porting any CRUD behavior.
4. Replace `model-api.ts` with `WorkspaceGateway`, run the existing React tests once with the HTTP adapter and once with a fake MCP adapter.
5. Run the published Epic module in the actual target host and verify resource loading, `AssemblyLoadContext` dependency resolution for `ModelContextProtocol.Extensions.Apps`, and the Apps capability handshake. This cannot be proven from SDK documentation because the selected production host and Epic module package have not been supplied.

The one architectural decision I would make now, rather than defer, is this: **Workspace's browser boundary becomes MCP tools, not HTTP**. Everything else—the React component tree, hash navigation, Tailwind/Radix components, bundled documentation, diagram projection, and most feature state—can remain substantially as it is. This gives Epic a native MCP App instead of a web application merely displayed near MCP.