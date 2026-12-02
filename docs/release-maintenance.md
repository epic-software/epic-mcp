# Release maintenance

This page is for maintainers. To install Epic, start with the [quick start](../README.md#quick-start).

## Package checks

- Build and verify Windows x64 and Linux x64 bundles using the [release workflows](../.github/workflows/). Bundles include the runtime and database tool.
- Use the published checksum to verify the downloaded archive. A checksum distributed alongside a file detects corruption but does not, on its own, authenticate the publisher.
- Check Windows Authenticode signatures and timestamps. Do not publish an unsigned Windows bundle if signing fails. Linux release archives provide checksums, not a publisher signature.
- Smoke-test startup and module discovery with a temporary database. Keep package checks separate from client acceptance and record the exact build tested.

## Configure Windows signing

1. Configure Microsoft Artifact Signing with a validated identity and a Public Trust certificate profile. Grant the Microsoft Entra service principal the Artifact Signing Certificate Profile Signer role at the narrowest applicable scope.
2. Configure OIDC federation for the release environment. Use the subject format `repo:<owner>/<repository>:environment:production` and the audience `api://AzureADTokenExchange`. Restrict the `production` environment to the release branch and keep reviewer approval enabled.
3. Set `SIGNING_AZURE_CLIENT_ID`, `SIGNING_AZURE_TENANT_ID`, and `SIGNING_AZURE_SUBSCRIPTION_ID` on the environment. Configure the signing endpoint, account, and certificate profile for your deployment. No client secret is needed.

GitHub Actions signs Epic-owned Windows binaries. Third-party binaries retain their original signatures. Microsoft Artifact Signing does not provide Apple Developer ID signing or notarization.

## Recovery

Keep the previous verified package with its matching database backup. Stop users of the database before restoring it, especially when an upgrade cannot be reversed. See the [recovery reference](../scripts/README.md#update-guarantees-and-recovery).
