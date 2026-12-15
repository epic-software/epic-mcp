# Security policy

## Report a vulnerability

Do not post vulnerabilities, credentials, or personal data in public issues or pull requests. In this repository’s **Security** tab, choose **Report a vulnerability** if it is available. If it is unavailable, contact a maintainer privately before sending details. Include the affected build, observed impact, and enough information to investigate. Use sanitized examples instead of real data.

**Maintainers:** Before a public release, enable private reporting, confirm the route works for a reporter, and assign someone to monitor it.

## Supported versions

Epic does not yet publish a support or response-time commitment. Include your release tag or commit when reporting an issue.

## Run Epic safely

- Connect the stdio host only to trusted clients. Keep tokens and databases out of source, logs, and support reports.
- Restrict the host with `MCP_ALLOWED_ACTIONS` and `MCP_ALLOWED_WORKSPACES` when the default access is too broad. A client-supplied workspace ID is not a security boundary. In connected mode (`EPIC_HOSTED_URL`) the workspace limit cannot narrow what the remote host serves, so Epic does not start with Index or Backlog while `MCP_ALLOWED_WORKSPACES` is set, even to an empty value.
- Keep any optional HTTP UI on loopback with a private `MCP_UI_TOKEN`. Do not expose it through a proxy without a separate security review.

See [deployment safeguards](docs/security-configuration.md) and [provider access](docs/provider-access.md).
