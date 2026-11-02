## Run

- Requires Node.js 24 or newer. The server uses built-in SQLite and TypeScript execution to avoid additional database services and runtime dependencies.

```powershell
npm ci
npm run dev
```

- Vite prints the local URL and serves the UI and API together.
- `npm run build` checks TypeScript and creates `dist`.
- `npm run preview` serves the build with the same local API.
- `npm start` serves the production build and API at http://127.0.0.1:3000 after a build.
- `npm test` runs all domain, SQLite, HTTP, scenario and concept matching tests. Database tests use isolated databases.

## Storage and boundaries

| Location | Responsibility and reason |
|---|---|
| `src/domain/model.ts` | Shared model contracts and input validation keep valid content consistent across API operations. |
| `server/schema.sql` | Required parent identity and context-specific concept uniqueness protect relational integrity. |
| `server/store.ts` | Prepared SQL and one-time initialization keep persistence independent of the UI. |
| `server/seed.json` | A portable source snapshot avoids depending on another checkout at runtime. |
| `server/finding-model.json` and `src/domain/concept-structure.ts` | Shared-content references keep the Finding boundary distinct from its related evidence definitions. |
| `server/api.ts` | Scoped JSON operations let the UI and other clients use the same validation and ownership rules. |
| `src/lib/model-api.ts` and `src/hooks/use-model.ts` | API loading and save state stay outside page presentation. |
| `src/components/model-pages.tsx` and `model-forms.tsx` | Boundary and language editing use shadcn/ui and Tailwind CSS. |
| `src/data/review-workflow.json` and `src/components/context-workflow.tsx` | A portable workflow snapshot keeps review-specific stages scoped to their context and separate from saved boundary edits. |
| `src/components/app-shell.tsx` | Shell and page viewmodels keep navigation independent of model storage. |
| `src/data/code-review-scenarios.json` and `src/components/process-scenarios-page.tsx` | A read-only scenario snapshot keeps documented review outcomes separate from executable domain behavior. |
| `src/viewmodels/process-scenarios.ts` and `src/lib/scenario-navigation.ts` | Structured business fields, shared search and scroll selection keep navigation consistent with the visible scenarios. |
| `src/lib/concept-matching.ts` and `src/components/concept-definitions.tsx` | Context-specific matching and one shared popup expose saved definitions without hover requests or DOM rewriting. |
| `src/viewmodels/findings.ts`, `src/data/review-findings.ts` and `src/lib/finding-navigation.ts` | Repository-scoped revision projections keep sample Finding identity, authored evidence and publication separate. |
| `src/components/review-page.tsx`, `findings-page.tsx` and `finding-detail-page.tsx` | Shared shadcn controls keep list, quickview and detail interactions consistent. |
| `docs/finding-model.md` | Finding modeling requirements, source distinctions and verification coverage have one home. |
| `src/components/model-workspace.tsx`, `model-fields-panel.tsx` and `src/viewmodels/model-diagram.ts` | Mermaid UML class compartments expose field names and types while the separate inspector holds editing and constraint details. |

- The database defaults to `data/model.sqlite`, which is excluded from source control. Set `DDD_DATABASE` to use a different file.
- API endpoints: `GET /api/model`; `GET/POST /api/bounded-contexts`; `GET/PUT /api/bounded-contexts/:id`; `GET/POST /api/bounded-contexts/:id/concepts`; `GET/PUT /api/bounded-contexts/:id/concepts/:conceptId`.
- The API is intended for local use and binds to loopback. Shared hosting would need authentication and an authorization policy.
- Top navigation follows DOMAIN, REPOSITORIES, REVIEW, INDEX, PROMPTS. The navigation row scrolls horizontally on narrow screens so every section remains reachable.
- Sidebar groups and context shortcuts follow the [navigation contract](docs/requirements.md#navigation-and-shell).
- Open a context's Concepts page to see its UML class model or switch to List. Open Finding for its scoped model. Class boxes show typed scalar fields and relationship roles; Hide fields simplifies the diagram. Select a class to edit fields and constraints in the right sidebar; on mobile, Open fields opens a right sheet. See [Finding model requirements](docs/finding-model.md) for ownership, field contracts and verification coverage.
- REVIEW opens the Findings list at `#review`; details use `#review/findings/<id>`. This is a labelled sample preview using project-owned Finding viewmodels and standard shadcn React controls with Tailwind CSS. Draft edits and new sample Findings stay in memory until reload. See [Review findings requirements](docs/requirements.md#review-findings) for contracts and verification.
- The Finding model imports the recommendation from flag-finding-ddd.md as Draft. Runtime acceptance and immutable report storage remain descriptions of the modeled application. See [Finding model requirements](docs/finding-model.md).
- The Concept classification value AggregateRoot replaces Aggregate, which is rejected by the new API. SQLite version two retains existing model records during its transactional schema update and imports the Finding definitions once. Later definition and relationship edits survive restarts.
- Model JSON contains relationships and fields. SQLite version three adds owned field storage while retaining existing definitions and links. Concept endpoints expose structure reads, named relationship edits/removals, atomic member creation and field maintenance; their contracts are recorded in the Finding model requirements.
- The Scenario JSON contract uses business purpose, structured starting facts and interaction, outcomes and questions with blocked-design descriptions. The examples field has been removed. It replaces the earlier summary/Given/When/Then contract; existing scenario IDs are preserved. See the [scenario contract](src/viewmodels/process-scenarios.ts).
## Epic MCP architecture

- [Epic architecture](docs/epic-architecture.md) describes the five C# projects, composition and deployment.
- [Canonical requirements](docs/epic-requirements.md), [test boundaries](docs/epic-testing.md) and [verification evidence](docs/epic-verification.md) have separate owners.
- Use [Publish-Epic.ps1](scripts/Publish-Epic.ps1) to publish and [Test-Epic.ps1](scripts/Test-Epic.ps1) to run every C# suite with source hashes and raw receipts.

## Sources

- [Finding model requirements](docs/finding-model.md)
- [Finding and Flag design](../ddd-process/flag-finding-ddd.md)
- [Source context](../ddd-process/context-ddd.md)
- [shadcn/ui](https://ui.shadcn.com/docs/components)
- [Tailwind CSS](https://tailwindcss.com/docs/responsive-design)
- [Node SQLite](https://nodejs.org/docs/latest-v24.x/api/sqlite.html)
