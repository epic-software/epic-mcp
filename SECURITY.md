# Security policy

## Reporting a vulnerability

Please do not report vulnerabilities, credentials, or sensitive data in public issues or pull requests. Use the repository's **Security** tab and **Report a vulnerability** to submit a private report to the maintainers. Include affected versions, reproduction steps, impact, and any suggested mitigation; omit real secrets and personal data.

Before this policy is published, a repository administrator must enable private vulnerability reporting, verify that the report button works, and assign someone to monitor reports. Do not merge this policy until that route has been verified.

## Supported versions

The project has not yet established a release or support policy. Maintainers should assess reports against the current default branch while that policy is being decided; no response or remediation timeline is currently promised.

## Deployment considerations

- The MCP host communicates over stdio. Only connect it to trusted clients and protect any information passed to its tools.
- By default, an unset `MCP_ALLOWED_ACTIONS` permits all selected actions. Set an explicit comma-separated allowlist when restricting capabilities.
- By default, an unset `MCP_ALLOWED_WORKSPACES` lets the host serve every workspace in the database. Set it to a comma-separated list of workspace IDs to limit a host. A limited host hides other workspaces and their repositories, checkouts, Findings, Flags, pull request reviews, indexes, documents and dossiers, and cannot register a workspace outside the list. One exception: Flag IDs and Finding operation keys are unique across the database. A limited host that registers with one that a hidden workspace already uses is refused with a conflict, so it can learn that the identity is in use, and nothing else about it. Choose identities that cannot be guessed, such as random UUIDs. An empty value permits none, and an entry that is not a workspace ID stops startup. A workspace ID passed by a client is not a boundary, because the client chooses it; this setting is. Settings and the DOMAIN model are installation-wide and are not limited by it. See [the workspace access tests](tests/Epic.ContractTests/WorkspaceAccessTests.cs).
- The optional HTTP UI only accepts an explicit loopback HTTP URL and requires `MCP_UI_TOKEN` of at least 32 characters. Keep the token secret and do not expose the loopback service through a proxy without a separate security review.
- Findings and the model workspace store data in local SQLite databases. Protect their files and backups; avoid putting sensitive data in issues or test fixtures.
