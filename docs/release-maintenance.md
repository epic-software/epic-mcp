# Release maintenance

This page is for maintainers. To install Epic, start with the [quick start](../README.md#quick-start).

## Package checks

- The [beta workflow](../.github/workflows/beta-release.yml) builds and smoke-tests Windows x64, Linux x64, and Apple Silicon packages on pushes to main. It signs the Windows bundle before publishing. Bundles include the runtime and database tool.
- Start the [stable promotion workflow](../.github/workflows/production-release.yml) manually from main to promote packages from an immutable beta whose commit is reachable from main. Older betas may predate the Apple Silicon archive.
- Use the separate [Apple Silicon package check](macos-package.md) to verify macOS packaging before a release.
- Use the published checksum to verify the downloaded archive. A checksum distributed alongside a file detects corruption but does not, on its own, authenticate the publisher.
- Each `.sha256` file holds one `<sha256>  <file name>` line, which `sha256sum -c` and `shasum -a 256 -c` read. Beta publishing rejects any other content. Promotion accepts the hash-only files of older betas and publishes the stable checksum in the standard format. The [release policy checks](../scripts/release/test-release-policy.sh) cover both.
- Check Windows Authenticode signatures and timestamps. Do not publish an unsigned Windows bundle if signing fails. Linux and macOS release archives provide checksums, not a publisher signature.
- The Windows installer refuses a bundle unless every Epic binary has a valid, timestamped signature from the publisher named in [the installer](../scripts/install.ps1). The signing job reads that publisher from the installer and fails when a bundle is signed by another one. The publisher is the certificate subject, not the thumbprint: Artifact Signing issues short-lived certificates. If the identity behind the certificate profile changes, read the new subject with `(Get-AuthenticodeSignature Epic.Mcp.Host.exe).SignerCertificate.Subject` and update the installer first. That installer then refuses releases signed with the earlier subject.
- The [beta publisher](../scripts/release/publish-beta.sh) adds `install.ps1` and `install.sh` with checksums in the same format, copied from the released commit, to each beta. Promotion copies them when the beta has them. Older releases have none.
- Smoke-test startup and module discovery with a temporary database. Keep package checks separate from client acceptance and record the exact build tested.

## Verify build provenance manually

The beta workflow publishes [GitHub build attestations](https://docs.github.com/en/actions/concepts/security/artifact-attestations) for the final three packages and both installer scripts. Windows is attested after Authenticode signing and repacking. Stable promotion reuses the same asset bytes and commit, so the existing attestation also applies to the promoted file.

To verify a download before unpacking or running it:

1. Download the file from the exact release you want, and note the tag (beta or stable). Use a current [GitHub CLI](https://cli.github.com/) signed in to GitHub.com for the commands below. Installing Epic does not require the CLI.
2. Resolve the release tag to its source commit. Replace `TAG` with the release tag:

   ```text
   gh api --hostname github.com repos/epic-software/epic-mcp/commits/tags/TAG --jq .sha
   ```

3. Replace `FILE` with the downloaded archive or installer path, and `COMMIT_SHA` with the full SHA from step 2. Run this in PowerShell or a shell:

   ```text
   gh attestation verify "FILE" --repo epic-software/epic-mcp --signer-workflow epic-software/epic-mcp/.github/workflows/beta-release.yml --source-ref refs/heads/main --source-digest COMMIT_SHA --deny-self-hosted-runners
   ```

A successful [verification](https://cli.github.com/manual/gh_attestation_verify) confirms that the downloaded bytes match a build attested by Epic's beta workflow at that commit. It does not confirm stable promotion approval. Releases published before attestations were enabled have no build attestation. Installers still use their existing checksum checks and Windows Authenticode checks; they do not call GitHub CLI.

## Configure Windows signing

1. Configure Microsoft Artifact Signing with a validated identity and a Public Trust certificate profile. Grant the Microsoft Entra service principal the Artifact Signing Certificate Profile Signer role at the narrowest applicable scope.
2. Configure OIDC federation for the release environment. Use the subject format `repo:<owner>/<repository>:environment:production` and the audience `api://AzureADTokenExchange`. Restrict the `production` environment to the release branch and follow your deployment approval policy.
3. Set `SIGNING_AZURE_CLIENT_ID`, `SIGNING_AZURE_TENANT_ID`, and `SIGNING_AZURE_SUBSCRIPTION_ID` on the environment. Configure the signing endpoint, account, and certificate profile for your deployment. No client secret is needed.

Pin each action in the release workflows to a reviewed commit SHA so mutable tags cannot change the steps that build, sign or publish packages. GitHub Actions signs Epic-owned Windows binaries. Third-party binaries retain their original signatures. Microsoft Artifact Signing does not provide Apple Developer ID signing or notarization.

## Configure release publishing

Both publish jobs mint a GitHub App installation token scoped to this repository. Configure the Actions variable RELEASE_APP_ID and secret RELEASE_APP_PRIVATE_KEY. The App needs Contents and Workflows write permission for release tags and assets. Signing uses its separate Azure identity.

Store `RELEASE_APP_PRIVATE_KEY` as a secret of the `production` environment, not of the repository, so only jobs that run in that environment can read it. Limit the environment's deployment branches to `main`. Every push to main is signed and published as a prerelease unless the environment has required reviewers, so add reviewers if a prerelease should need an approval. These settings live in the repository settings and cannot be checked from this checkout.

## Recovery

- The Index timestamp upgrade stores revision times as UTC ticks. Earlier Epic binaries cannot read the upgraded Index timestamps. To roll back, restore the pre-upgrade database backup with the previous package. [Installer recovery](../scripts/README.md#update-guarantees-and-recovery)
- Preparation has 45 seconds to reach the Index rebuild's writer transaction. Once admitted, the rebuild and final checks can take longer on large databases. Explicit caller cancellation still applies.
- The Index timestamp migration refuses schema objects that depend on the tables it rebuilds. The guard can also refuse a custom view that uses a common table expression named after one of those tables. Use the Epic release schema for preparation. The older Workspace identity rebuild checks for extra columns on its rebuilt tables.

Keep the previous verified package with its matching database backup. Stop users of the database before restoring it, especially when an upgrade cannot be reversed. See the [recovery reference](../scripts/README.md#update-guarantees-and-recovery).
