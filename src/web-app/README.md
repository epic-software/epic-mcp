# Workspace review evidence

- Keep the Epic Segoe UI and Consolas font stacks inside the app root so host typography cannot replace them. Use regular weight 400 for body text.
- Align the reviewed-code and pull-request actions to the right of the Code review and Finding ID row. Wrap the actions on narrow screens.
- Use the original severity palette: red for critical, orange for high, amber for medium, and blue for low.
- Share light and dark theme tokens across the SPA, setup, cards, menus and forms. Use #f8fafc for the light canvas, #ffffff for light cards and #202a3b for light text. Use #0a0a0b for the dark canvas, #141619 for dark cards and #e3e7eb for dark text. Keep #7dd3fc actions with #0f172a text in both themes.
- Label the recorded Finding creation time **First seen at**.
- Show **Likelihood to occur** from the current revision's retained evidence when supplied. Resolve the metadata reference against that revision's report.
- Show a matching retained rationale as summary prose. Keep imported assessment classifications and publication status out of Finding detail.
- Put the Finding counter between the previous and next arrows at the right of the breadcrumb bar. Keep the collection breadcrumb available at narrow widths.
- Show reproduction provenance in the Reproduction tab. A reproduction plan can exist with an unavailable run inventory or with zero retained runs.
- Show a code excerpt under every step that cites it. Show the revision's other excerpts together in the Chain of events tab so missing links do not hide captured source. Only use authored excerpt IDs for step placement.

- Show the selected workspace Code as the sidebar title and group label, with its Name underneath. Use the persisted identity returned by workspace_open or workspace_launch. Keep the generic label for empty or unselected catalogs.

## Theme selection

- Use a single shadcn/ui icon button for theme changes in the app header and setup page. The sun switches to light and becomes a moon. The moon switches to dark and becomes a sun. Name the next action for mouse and keyboard users.
- Use one React theme provider and Tailwind v4's class-based dark variant. Apply the resolved theme to the document root so portaled menus and dialogs use the same tokens. Keep component colors semantic; do not force light surfaces inside the dark theme.
- Restore an explicit light or dark choice from epic-ui-theme in browser storage. An explicit choice wins over host and operating system updates. Before a choice, follow the MCP host theme, then the operating system, including changes while the app is open.
- Keep the switch usable when a sandbox denies browser storage. The selection lasts for the mounted session in that case. Synchronize stored preferences across accessible same-origin tabs.
- Apply the stored or system theme before rendering, then apply the host preference when the connection supplies it. Preserve host style variables without letting host theme updates overwrite an explicit selection.
- Send the current theme to the embedded Index on load and on every switch, even while it is idle. Apply the same root theme and tokens in the child. Accept theme messages only from its parent and only with a light or dark value.
- Use theme tokens for code highlighting, severity badges, canvas grids and setup fields so text remains readable in both modes.

## Repository overview

- Put each repository heading above its own responsive grid of pull request tiles so the checkout remains the shared context. Show one tile per pull request, with one column on narrow screens, two from 768 px and three from 1280 px. A repository without pull requests shows an empty message instead of a tile.
- Use native React shadcn/ui Cards, Buttons, Badges, Inputs and DropdownMenus with Tailwind v4 utilities. Put repository identity, workspace and checkout path in the section heading. Put pull request identity, status and draft marker in the tile header, Review in the body, and observation date and provider action in the footer.
- Browse pull requests directly from Azure DevOps without persisting the list. Choosing Review imports only that request locally. Show whether it is already local. Keep provider actions available and observation dates in UTC. Keep Findings and their filters on the review pages.
- Search repository names, short keys, workspace names, checkout paths, pull request titles, numbers and external references without case sensitivity. Ignore surrounding whitespace. A repository match keeps all its pull requests; a pull request match shows only matching tiles beneath their owning repository heading.
- Combine search with All repositories or With pull requests. Apply displayed counts to the matching requests. Preserve separate checkouts of the same repository.
- Distinguish loading, failed requests, empty catalogs and searches with no matches. Show provider failures within their repository instead of substituting stale local records. Offer retry after failure and clear filters after an empty search.

## Pull request detail

- Use native React shadcn/ui Alert, Card, Collapsible, Tabs, Badge and Button components with Tailwind v4 utilities. Follow the reference layout: review banner and file rows on the left, summary card on the right. Stack the summary below the evidence on narrow screens and keep the desktop summary sticky.
- Review imports the selected request's metadata, then opens its detail route. Opening an existing local review does not import other requests. A direct detail route for an external request fails until the person chooses Review.
- Show the title, author, source and target branches, status, draft state and Azure DevOps action. Keep the repository navigation active for detail routes.
- Show expandable file rows, separate added, modified and removed line counts, totals, commits and description. A replaced line counts once as modified; unmatched lines remain added or removed. Keep unavailable counts unknown, including totals, instead of presenting them as zero.
- Keep required reviewer decisions separate from minimum approval counts and blocking policy results. Drafts, closed requests, conflicts, rejected reviews and incomplete checks must not appear ready. An unknown merge evaluation remains pending.
- Show reviewer votes, required participation, policies, unresolved conversations and observation date. Keep merge decisions and full file diffs in Azure DevOps through working provider links.
- Read detail evidence from Azure DevOps only for a request already retained locally. Provider detail failures show a retry action without adding local records.

## Setup assets

- Use the active card, background, border and foreground tokens for the create box and inputs so setup follows the selected theme.
- Cap the centered create tile at 30.6 rem, 15% below its previous 36 rem width. Let it fit the available width on smaller screens.
- Restrict the square grid, warm tint and centered vignette to the create workspace page. Other pages use the flat theme background. Keep 100 px major lines and 20 px minor lines on setup, with 18% and 6% opacity in dark mode, 10% and 3.5% in light mode.
- Register Silkscreen Regular from the bundled font bytes because a host sandbox can reject font URL loads.
- Use sentence-case, medium-weight field labels and a sky-blue launch action matching the + accent. Use a muted fill while the form is incomplete.
- Each selected folder exposes an editable repository name and a required short key. Launch is available only when the workspace name and every repository field contain text.
- Send repository path, name, and shortKey together to workspace_launch. Preserve the entered labels after a restart, and reject retries that change a name or short key.
- Keep PROCEED TO EMPTY EPICNESS → centered at the bottom in 12 px text at 50% opacity. An eight-second amber glow repeats slowly to keep it secondary to the launch action. Use a gentler twelve-second cycle when reduced motion is preferred.
- The footer link opens the Domain page through the SPA's #domain route, so setup can be skipped without registering a workspace.
- The trace launcher's `--current` mode serves the Workspace HTML embedded in the selected build so the view and its MCP tools ship together.
- For development, pass an explicit host DLL to the trace launcher or browser host and set `EPIC_WORKSPACE_UI` to an absolute HTML path. Reopen the view to load the rebuilt asset.

- Request Azure DevOps navigation through the MCP host from repository cards and review details. Offer a selectable URL if the host blocks navigation.
- Show provider failures with the returned reason and a retry action. An empty list means Azure DevOps returned no pull requests.

## Sources

- [Review evidence model](../Epic.Labs.Workspace/finding-model.json)
- [Workspace persistence tests](../../tests/Epic.ContractTests/WorkspacePersistenceTests.cs)
- [Finding presentation tests](tests/findings.test.ts)
- [Repository overview selection tests](tests/repository-reviews.test.ts)
- [Pull request detail state and route tests](tests/pull-request-detail.test.ts)
- [Repository gateway tests](tests/mcp-workspace-gateway.test.ts)
- [Publish verification for Workspace review tools](../../scripts/Test-EpicMcp.mjs)
- [Theme preference tests](tests/theme.test.ts)
- [shadcn/ui Vite theme provider](https://ui.shadcn.com/docs/dark-mode/vite)
- [Tailwind CSS dark mode](https://tailwindcss.com/docs/dark-mode)
