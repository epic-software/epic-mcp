using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.UnitTests;

/// <summary>
/// Pins the grant and validation rules before either transport can read a credential.
/// </summary>
public sealed class ProviderCredentialsTests
{
    private static ProviderCredentials Sut(string scopes, Func<string, string?> read) => new(scopes, read);

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments("GitHub", "https://github.com", "EPIC_GITHUB_TOKEN")]
    [Arguments("AzureDevOps", "https://dev.azure.com/northwind", "EPIC_ADO_PAT")]
    public async Task Grants_OnlyUseTheSelectedProvidersUsableToken(string provider, string endpoint, string variable)
    {
        var workspace = Guid.NewGuid();
        var reads = new List<string>();
        string? value = null;
        ProviderCredentials credentials = Sut($"{workspace:D}={endpoint}", name =>
        {
            reads.Add(name);
            return value;
        });
        var approved = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, provider, new Uri(endpoint));
        WorkspaceProviderConnection unapproved = approved with { WorkspaceId = Guid.NewGuid() };

        foreach (string? token in new[] { "known-secret", null, "", " ", "line\nbreak", "tökén" })
        {
            value = token;
            reads.Clear();
            ProviderCredential anonymous = credentials.ForConnection(unapproved);
            await Assert.That(anonymous.IsAnonymous).IsTrue();
            await Assert.That(reads).IsEmpty();

            ProviderCredential host = credentials.ForHost(provider);
            ProviderCredential scoped = credentials.ForConnection(approved);
            await Assert.That(reads).IsEquivalentTo(new[] { variable, variable }, CollectionOrdering.Matching);
            await Assert.That(host.Grant).IsEqualTo(ProviderGrant.Host);
            await Assert.That(scoped.Grant).IsEqualTo(ProviderGrant.Workspace);

            bool valid = token == "known-secret";
            bool missing = string.IsNullOrWhiteSpace(token);
            await Assert.That(host.MissingVariable).IsEqualTo(missing ? variable : null);
            await Assert.That(host.IsInvalid).IsEqualTo(!valid && !missing);
            await Assert.That(scoped.IsInvalid).IsEqualTo(host.IsInvalid);
            await Assert.That(scoped.IsAnonymous).IsEqualTo(missing);
            await Assert.That(host.Fingerprint).IsEqualTo(scoped.Fingerprint);
            await Assert.That(host.Secret).IsEqualTo(valid ? token : null);
            await Assert.That(scoped.Secret).IsEqualTo(host.Secret);
            await Assert.That(credentials.IsConfigured(provider)).IsEqualTo(valid);
            await Assert.That(host.ToString()).DoesNotContain("known-secret", StringComparison.Ordinal);
            await Assert.That(scoped.ToString()).DoesNotContain("known-secret", StringComparison.Ordinal);
        }
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments("GitHub", ProviderGrant.Host, "known-secret", true)]
    [Arguments("GitHub", ProviderGrant.Host, null, true)]
    [Arguments("GitHub", ProviderGrant.Host, "line\nbreak", false)]
    [Arguments("GitHub", ProviderGrant.Workspace, "known-secret", false)]
    [Arguments("AzureDevOps", ProviderGrant.Host, "known-secret", false)]
    [Arguments("github", ProviderGrant.Host, "known-secret", false)]
    public async Task Credential_IsAdmittedOnlyForItsOwnProviderAndGrantWithATokenThatWasNotRefused(
        string provider, ProviderGrant grant, string? token, bool admitted)
    {
        var credential = new ProviderCredential(provider, grant, token);

        await Assert.That(credential.IsAdmittedFor("GitHub", ProviderGrant.Host)).IsEqualTo(admitted);
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments(ProviderGrant.Host, "known-secret", true)]
    [Arguments(ProviderGrant.Workspace, "known-secret", true)]
    [Arguments(ProviderGrant.Workspace, null, true)]
    [Arguments(ProviderGrant.Host, null, false)]
    [Arguments(ProviderGrant.Host, "line\nbreak", false)]
    [Arguments(ProviderGrant.Workspace, "line\nbreak", false)]
    public async Task Credential_CanBeSentWithItsTokenOrAsAnApprovedPublicRead(ProviderGrant grant, string? token, bool sendable)
    {
        var credential = new ProviderCredential("GitHub", grant, token);

        await Assert.That(credential.CanBeSent).IsEqualTo(sendable);
    }
}
