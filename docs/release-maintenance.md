# Release maintenance

This page is for maintainers. To install Epic, start with the [quick start](../README.md#quick-start).

## Package checks

- The [beta workflow](../.github/workflows/beta-release.yml) builds and smoke-tests Windows x64, Linux x64, and Apple Silicon packages on pushes to main. It signs Epic Windows binaries before hashing the final archive. Bundles include the runtime and database tool.
- The release job signs and verifies one manifest with the beta tag, source commit, and SHA-256 of each archive and installer. It attests the final assets before creating the tag. A missing asset, signing error, invalid signature, or failed attestation stops publication.
- Start the [stable promotion workflow](../.github/workflows/production-release.yml) manually from main. It verifies the manifest against the immutable beta's tag and commit, verifies the assets, and copies the signed files byte for byte. Older betas without a signed manifest cannot be promoted.
- Each `.sha256` file holds one `<sha256>  <file name>` line for `sha256sum -c` or `shasum -a 256 -c`. Use the signed manifest to authenticate the archive. The sidecar only checks its bytes against a download from the same release.
- Use the [Apple Silicon package check](macos-package.md) for a pre-release build or a manual signed release check.
- The Windows installer refuses a bundle unless every Epic binary has a valid, timestamped signature from the publisher named in [the installer](../scripts/install.ps1). The signing job reads that publisher from the installer and fails when a bundle is signed by another one. The publisher is the certificate subject, not the thumbprint: Artifact Signing issues short-lived certificates. If the identity behind the certificate profile changes, read the new subject with `(Get-AuthenticodeSignature Epic.Mcp.Host.exe).SignerCertificate.Subject` and update the installer first. That installer then refuses releases signed with the earlier subject.
- Smoke-test startup and module discovery with a temporary database. Keep package checks separate from client acceptance and record the exact build tested.

## Configure Windows signing

1. Configure Microsoft Artifact Signing with a validated identity and a Public Trust certificate profile. Grant the Microsoft Entra service principal the Artifact Signing Certificate Profile Signer role at the narrowest applicable scope.
2. Configure OIDC federation for the release environment. Use the subject format `repo:<owner>/<repository>:environment:production` and the audience `api://AzureADTokenExchange`. Restrict the `production` environment to the release branch and follow your deployment approval policy.
3. Set `SIGNING_AZURE_CLIENT_ID`, `SIGNING_AZURE_TENANT_ID`, and `SIGNING_AZURE_SUBSCRIPTION_ID` on the environment. Configure the signing endpoint, account, and certificate profile for your deployment. No client secret is needed.

Pin each action in the release workflows to a reviewed commit SHA so mutable tags cannot change the steps that build, sign or publish packages. GitHub Actions signs Epic-owned Windows binaries. Third-party binaries retain their original signatures. Microsoft Artifact Signing does not provide Apple Developer ID signing or notarization.

## Configure the manifest key

1. Use a production Key Vault with Azure RBAC and create a non-exportable RSA 3072 key with the `sign` operation. Choose RSA-HSM on a Premium vault when hardware protection is approved.
2. Grant the dedicated manifest-signing principal a custom role with the single data action `Microsoft.KeyVault/vaults/keys/sign/action` at the named key scope. Review direct and inherited assignments for broader rights. The protected infrastructure bootstrap creates the key and exports its public material.
3. Configure `production-signing` for `main` with independent approval and the `epic-release-signing-prd` private-network runner group. Allow the beta and signing preflight workflows from `main` in that group. Match the manifest principal's federated credential to the actual subject of that environment. Set `AZURE_MANIFEST_SIGN_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, and `RELEASE_KEY_ID` there. Use the versioned key URL `https://<vault>.vault.azure.net/keys/<name>/<version>` to keep key changes under release control.
4. Download the public key with `az keyvault key download --id "$RELEASE_KEY_ID" --encoding PEM --file release-public.pem`. Put the PEM between the key markers in `scripts/install.sh` and [the macOS guide](macos-package.md). In `scripts/install.ps1`, add a hashtable with `Modulus` and `Exponent` as standard base64 strings representing the unsigned RSA parameters. Run `node --test scripts/tests/release-keys.test.mjs` to check that all three match.
5. To rotate, bootstrap a new key name and authorize it separately. Promote installers carrying both pins while the old key is still active. Switch `RELEASE_KEY_ID` after that stable release is available. Keep the old assignment through the approved rollback window and retain its public key for historical verification.

Run **Verify Epic release signing** manually from `main` before the automatic signing workflow goes live. The production preflight signs fixture bytes and verifies the installer pin using the release signing script. For a sandbox run, configure `sandbox-signing` with its own federated identity, key ID, `SANDBOX_RELEASE_PUBLIC_KEY`, and `SANDBOX_UNASSIGNED_KEY_ID`. The latter key proves signing scope is limited to the assigned key. The `epic-release-signing-sandbox` runner group should allow the preflight workflow from `main`. The sandbox pin stays outside the installer sources.

## Roll out manifest enforcement

Land the signing preflight and its signing and pin checks ahead of the automatic signing job. Run a sandbox preflight and then production preflight with the exact key ID and installer pins. The next merge can trigger publication, so check the release job's environment and App credential before merging it.

1. Publish a beta from main with the production key and matching pins. Verify each downloaded asset with `gh attestation verify <asset> --repo epic-software/epic-mcp --signer-workflow epic-software/epic-mcp/.github/workflows/beta-release.yml --source-ref refs/heads/main`. Record the first successful signing run, Azure role review, and attestation results.
2. Promote that beta to stable. Confirm the latest stable API points to the promoted release and that the archives, manifest, and signature match the beta byte for byte.
3. Change `manifest_policy` in `scripts/install.sh` and `$manifestPolicy` in `scripts/install.ps1` from `rollout` to `required`. Run `./epic.ps1 test -Suite scripts` on Windows and Linux, then merge the enforcement change. Use the current installers from main for the signed stable release. Installer copies published during rollout retain the rollout policy.

The current stable release must carry a valid manifest before step 3. Once enforcement is active, use a historical release's own commit to install an older version that lacks a signed manifest.

## Configure release publishing

Both publish jobs mint a GitHub App installation token scoped to this repository. Configure `RELEASE_APP_ID` and `RELEASE_APP_PRIVATE_KEY` for `production-signing`, which publishes betas, and `production`, which promotes stable. The App needs Contents and Workflows write permission for release tags and assets.

Scope the App credential to the publishing environments so access follows their review rules. Pushes to `main` queue a beta release and wait for `production-signing` approval before obtaining the manifest identity or publishing token. Stable promotion remains a separate manual workflow.

## Recovery

Keep the previous verified package with its matching database backup. Stop users of the database before restoring it, especially when an upgrade cannot be reversed. See the [recovery reference](../scripts/README.md#update-guarantees-and-recovery).

## Sources

- [Release policy checks](../scripts/release/test-release-policy.sh)
- [Azure Key Vault sign operation](https://learn.microsoft.com/en-us/rest/api/keyvault/keys/sign/sign)
- [Azure CLI Key Vault public-key download](https://learn.microsoft.com/en-us/cli/azure/keyvault/key#az-keyvault-key-download)
- [GitHub CLI attestation verification](https://cli.github.com/manual/gh_attestation_verify)
