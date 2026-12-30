# Release maintenance

This page is for maintainers. To install Epic, start with the [quick start](../README.md#quick-start).

## Package checks

- The [beta workflow](../.github/workflows/beta-release.yml) builds and smoke-tests Windows x64, Linux x64, and Apple Silicon packages on pushes to main. It signs the Windows bundle before publishing. Packages marked `ASP.NET-CORE-RUNTIME` require ASP.NET Core Runtime 11 for the package architecture. Windows also needs the separate x64 .NET Runtime 11. Run the packaged database tool with `--check-runtime` before database preparation. See [Check the runtime](install/local-mcp.md#check-the-runtime). Older self-contained archives need no runtime check. Promotion preserves the selected beta’s runtime requirement.
- Start the [stable promotion workflow](../.github/workflows/production-release.yml) manually from main to promote packages from an immutable beta whose commit is reachable from main. Older betas may predate the Apple Silicon archive.
- Use the separate [Apple Silicon package check](../.github/workflows/macos-package.yml) to verify macOS packaging before a release.
- Use the published checksum to verify the downloaded archive. A checksum distributed alongside a file detects corruption but does not, on its own, authenticate the publisher.
- Each `.sha256` file holds one `<sha256>  <file name>` line, which `sha256sum -c` and `shasum -a 256 -c` read. Beta publishing rejects any other content. Promotion accepts the hash-only files of older betas and publishes the stable checksum in the standard format. The [release policy checks](../scripts/release/test-release-policy.sh) cover both.
- Check Windows Authenticode signatures and timestamps. Do not publish an unsigned Windows bundle if signing fails. Linux and macOS release archives provide checksums, not a publisher signature.
- The Windows installer refuses a bundle unless every Epic binary has a valid, timestamped signature from the publisher named in [the installer](../scripts/install.ps1). The signing job reads that publisher from the installer and fails when a bundle is signed by another one. The publisher is the certificate subject, not the thumbprint: Artifact Signing issues short-lived certificates. If the identity behind the certificate profile changes, read the new subject with `(Get-AuthenticodeSignature Epic.Mcp.Host.exe).SignerCertificate.Subject` and update the installer first. That installer then refuses releases signed with the earlier subject.
- The [beta publisher](../scripts/release/publish-beta.sh) adds `install.ps1` and `install.sh` with checksums in the same format, copied from the released commit, to each beta. Promotion copies them when the beta has them. Older releases have none.
- Smoke-test startup and module discovery with a temporary database. Keep package checks separate from client acceptance and record the exact build tested.

## Verify build provenance manually

The beta workflow publishes build attestations for the final three packages and both installer release assets. The Windows archive is attested after Authenticode signing and repacking. Verify the installer asset from a tagged release. The Windows bootstrap URL serves the Git blob with LF line endings, while the attested installer asset has CRLF line endings. Stable promotion copies the same asset bytes. [GitHub build attestations](https://docs.github.com/en/actions/concepts/security/artifact-attestations)

To verify a download before unpacking or running it:

1. Download the asset from the exact beta or stable release and note its tag. Sign in to GitHub.com with the current GitHub CLI. [GitHub CLI](https://cli.github.com/)
2. Verify that the asset belongs to that immutable release. Replace `TAG` and `FILE` with the release tag and downloaded file path.

   ```text
   gh release verify-asset TAG "FILE" --repo epic-software/epic-mcp
   ```

3. Resolve the verified release tag to its source commit.

   ```text
   gh api --hostname github.com repos/epic-software/epic-mcp/commits/tags/TAG --jq .sha
   ```

4. Verify the build attestation using the full `COMMIT_SHA` from step 3.

   ```text
   gh attestation verify "FILE" --repo epic-software/epic-mcp --signer-workflow epic-software/epic-mcp/.github/workflows/beta-release.yml --source-ref refs/heads/main --source-digest COMMIT_SHA --deny-self-hosted-runners
   ```

- The release check binds the downloaded bytes to the selected tag. The build check binds those bytes to the beta workflow and its source commit. A candidate skipped by the publisher can still have a build attestation. [Release verification](https://cli.github.com/manual/gh_release_verify-asset) · [Build verification](https://cli.github.com/manual/gh_attestation_verify)
- The beta workflow verifies each build attestation before publication. The attestation job runs on a GitHub-hosted runner outside the production environment so only the Windows signing job receives that environment's Azure identity. [Beta workflow](../.github/workflows/beta-release.yml)
- Releases from before this workflow change have no Epic build attestation. GitHub CLI is optional for installation. The installers run their documented checksum and platform signature checks. [Installer checks](../scripts/README.md#update-guarantees-and-recovery)

## Configure Windows signing

1. Configure Microsoft Artifact Signing with a validated identity and a Public Trust certificate profile. Grant the Microsoft Entra service principal the Artifact Signing Certificate Profile Signer role at the narrowest applicable scope.
2. Configure OIDC federation for the release environment. Use the subject format `repo:<owner>/<repository>:environment:production` and the audience `api://AzureADTokenExchange`. Restrict the `production` environment to the release branch and follow your deployment approval policy.
3. Set `SIGNING_AZURE_CLIENT_ID`, `SIGNING_AZURE_TENANT_ID`, and `SIGNING_AZURE_SUBSCRIPTION_ID` on the environment. Configure the signing endpoint, account, and certificate profile for your deployment. No client secret is needed.

Pin each action in the release workflows to a reviewed commit SHA so mutable tags cannot change the steps that build, sign or publish packages. GitHub Actions signs Epic-owned Windows binaries. Third-party binaries retain their original signatures. Microsoft Artifact Signing does not provide Apple Developer ID signing or notarization.

## Configure release publishing

Both publish jobs mint a GitHub App installation token scoped to this repository. Configure the Actions variable RELEASE_APP_ID and secret RELEASE_APP_PRIVATE_KEY. The App needs Contents and Workflows write permission for release tags and assets. Signing uses its separate Azure identity.

Store `RELEASE_APP_PRIVATE_KEY` as a secret of the `production` environment, not of the repository, so only jobs that run in that environment can read it. Limit the environment's deployment branches to `main`. Every push to main is signed and published as a prerelease unless the environment has required reviewers, so add reviewers if a prerelease should need an approval. These settings live in the repository settings and cannot be checked from this checkout.

## Verify the sandbox manifest signer

- The [manual signing preflight](../.github/workflows/release-signing-preflight.yml) runs on `main` in the protected sandbox environment. It verifies a sandbox signature with the sandbox public key.
- Each denied operation must return Key Vault's `ForbiddenByRbac` error. A firewall denial gives no evidence that the role is restricted. [Sandbox checks](../scripts/tests/check-sandbox-signer.test.mjs)
- Windows and Linux pull request CI check the installer key pins and verify that a rollout checksum mismatch leaves the installed package and database intact. [Installer tests](../scripts/tests/Test-Installer.ps1)

## Recovery

- The Index timestamp upgrade stores revision times as UTC ticks. Earlier Epic binaries cannot read the upgraded Index timestamps. To roll back, restore the pre-upgrade database backup with the previous package. [Installer recovery](../scripts/README.md#update-guarantees-and-recovery)
- Preparation has 45 seconds to reach the Index rebuild's writer transaction. Once admitted, the rebuild and final checks can take longer on large databases. Explicit caller cancellation still applies.
- The Index timestamp migration refuses schema objects that depend on the tables it rebuilds. The guard can also refuse a custom view that uses a common table expression named after one of those tables. Use the Epic release schema for preparation. The older Workspace identity rebuild checks for extra columns on its rebuilt tables.

Keep the previous verified package with its matching database backup. Stop users of the database before restoring it, especially when an upgrade cannot be reversed. See the [recovery reference](../scripts/README.md#update-guarantees-and-recovery).
