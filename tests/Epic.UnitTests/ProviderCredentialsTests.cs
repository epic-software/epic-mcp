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

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task Factories_CreateEachKindUnderItsGrant()
    {
        var personal = ProviderCredential.PersonalToken("GitHub", ProviderGrant.Host, "known-secret", "EPIC_GITHUB_TOKEN");
        var approved = ProviderCredential.PersonalToken("GitHub", ProviderGrant.Workspace, "known-secret");
        var installation = ProviderCredential.Installation("GitHub", "known-secret");
        var anonymous = ProviderCredential.Anonymous("GitHub");

        await Assert.That(personal.Kind).IsEqualTo(ProviderCredentialKind.PersonalToken);
        await Assert.That(personal.Grant).IsEqualTo(ProviderGrant.Host);
        await Assert.That(personal.MissingVariable).IsNull();
        await Assert.That(approved.Kind).IsEqualTo(ProviderCredentialKind.PersonalToken);
        await Assert.That(approved.Grant).IsEqualTo(ProviderGrant.Workspace);
        await Assert.That(installation.Kind).IsEqualTo(ProviderCredentialKind.Installation);
        await Assert.That(installation.Grant).IsEqualTo(ProviderGrant.Workspace);
        await Assert.That(installation.IsAnonymous).IsFalse();
        await Assert.That(installation.Secret).IsEqualTo("known-secret");
        await Assert.That(installation.IsAdmittedFor("GitHub", ProviderGrant.Workspace)).IsTrue();
        await Assert.That(installation.CanBeSent).IsTrue();
        await Assert.That(anonymous.Kind).IsEqualTo(ProviderCredentialKind.Anonymous);
        await Assert.That(anonymous.Grant).IsEqualTo(ProviderGrant.Workspace);
        await Assert.That(anonymous.IsAnonymous).IsTrue();
        await Assert.That(anonymous.Secret).IsNull();
        await Assert.That(anonymous.CanBeSent).IsTrue();
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task Factories_KeepTheKindOfATokenThatIsMissingOrRefused()
    {
        var missing = ProviderCredential.PersonalToken("GitHub", ProviderGrant.Host, null, "EPIC_GITHUB_TOKEN");
        var publicRead = ProviderCredential.PersonalToken("GitHub", ProviderGrant.Workspace, " ");
        var refused = ProviderCredential.Installation("GitHub", "line\nbreak");

        await Assert.That(missing.Kind).IsEqualTo(ProviderCredentialKind.PersonalToken);
        await Assert.That(missing.MissingVariable).IsEqualTo("EPIC_GITHUB_TOKEN");
        await Assert.That(missing.CanBeSent).IsFalse();
        await Assert.That(publicRead.Kind).IsEqualTo(ProviderCredentialKind.Anonymous);
        await Assert.That(publicRead.IsAnonymous).IsTrue();
        await Assert.That(refused.Kind).IsEqualTo(ProviderCredentialKind.Installation);
        await Assert.That(refused.IsInvalid).IsTrue();
        await Assert.That(refused.IsAnonymous).IsFalse();
        await Assert.That(refused.Secret).IsNull();
        await Assert.That(refused.CanBeSent).IsFalse();
        await Assert.That(refused.IsAdmittedFor("GitHub", ProviderGrant.Workspace)).IsFalse();
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task Factories_NeverPutTheTokenInText()
    {
        (ProviderCredential Credential, string Text)[] credentials =
        [
            (ProviderCredential.PersonalToken("GitHub", ProviderGrant.Host, "known-secret"), "GitHub Host Configured"),
            (ProviderCredential.PersonalToken("GitHub", ProviderGrant.Workspace, "known-secret"), "GitHub Workspace Configured"),
            (ProviderCredential.PersonalToken("GitHub", ProviderGrant.Host, null), "GitHub Host Missing"),
            (ProviderCredential.Installation("GitHub", "known-secret"), "GitHub Workspace Installation"),
            (ProviderCredential.Installation("GitHub", "known-secret\n"), "GitHub Workspace Invalid"),
            (ProviderCredential.Anonymous("AzureDevOps"), "AzureDevOps Workspace Anonymous")
        ];

        foreach ((ProviderCredential credential, string text) in credentials)
        {
            await Assert.That(credential.ToString()).IsEqualTo(text);
        }
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task Installation_WithoutAToken_IsRefusedInsteadOfBecomingAPublicRead(string? token)
    {
        ArgumentException? failure = await Assert.That(() => ProviderCredential.Installation("GitHub", token!)).Throws<ArgumentException>();

        await Assert.That(failure!.ParamName).IsEqualTo("token");
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task Factories_RefuseACredentialWithoutAProvider()
    {
        await Assert.That(() => ProviderCredential.Installation(" ", "known-secret")).Throws<ArgumentException>();
        await Assert.That(() => ProviderCredential.PersonalToken("", ProviderGrant.Host, "known-secret")).Throws<ArgumentException>();
        await Assert.That(() => ProviderCredential.Anonymous(null!)).Throws<ArgumentException>();
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments("GitHub", "https://github.com", ProviderAccessKind.Discover)]
    [Arguments("GitHub", "https://github.com", ProviderAccessKind.Code)]
    [Arguments("GitHub", "https://github.com", ProviderAccessKind.Runs)]
    [Arguments("AzureDevOps", "https://dev.azure.com/northwind", ProviderAccessKind.Code)]
    [Arguments("AzureDevOps", "https://dev.azure.com/northwind", ProviderAccessKind.WorkItems)]
    public async Task ConnectionRequest_AnswersAsTheSynchronousGrant_WhateverTheAccessAndTheRepositories(
        string provider, string endpoint, ProviderAccessKind access)
    {
        var workspace = Guid.NewGuid();
        ProviderCredentials credentials = Sut($"{workspace:D}={endpoint}", _ => "known-secret");
        var approved = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, provider, new Uri(endpoint));
        WorkspaceProviderConnection unapproved = approved with { WorkspaceId = Guid.NewGuid() };

        foreach (WorkspaceProviderConnection connection in new[] { approved, unapproved })
        {
            ProviderCredential expected = credentials.ForConnection(connection);
            ProviderCredential forAll = await credentials.ForConnectionAsync(new(connection, access, []), CancellationToken.None);
            ProviderCredential forOne = await credentials.ForConnectionAsync(new(connection, access, ["42"]), CancellationToken.None);

            foreach (ProviderCredential actual in new[] { forAll, forOne })
            {
                await Assert.That(actual.Provider).IsEqualTo(expected.Provider);
                await Assert.That(actual.Grant).IsEqualTo(ProviderGrant.Workspace);
                await Assert.That(actual.Kind).IsEqualTo(expected.Kind);
                await Assert.That(actual.Secret).IsEqualTo(expected.Secret);
            }
        }

        await Assert.That(credentials.ForConnection(approved).Kind).IsEqualTo(ProviderCredentialKind.PersonalToken);
        await Assert.That(credentials.ForConnection(unapproved).Kind).IsEqualTo(ProviderCredentialKind.Anonymous);
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments("known-secret")]
    [Arguments(null)]
    [Arguments("line\nbreak")]
    public async Task OriginRequest_AnswersAsTheHostGrant_WhateverTheOriginAndTheAccess(string? token)
    {
        ProviderCredentials credentials = Sut(string.Empty, _ => token);
        ProviderCredential expected = credentials.ForHost("GitHub");

        foreach (ProviderAccessKind access in Enum.GetValues<ProviderAccessKind>())
        {
            ProviderCredential actual = await credentials.ForOriginAsync(
                new("GitHub", new Uri("https://github.com/northwind/ledger"), access), CancellationToken.None);

            await Assert.That(actual.Grant).IsEqualTo(ProviderGrant.Host);
            await Assert.That(actual.Kind).IsEqualTo(ProviderCredentialKind.PersonalToken);
            await Assert.That(actual.Secret).IsEqualTo(expected.Secret);
            await Assert.That(actual.MissingVariable).IsEqualTo(expected.MissingVariable);
            await Assert.That(actual.IsInvalid).IsEqualTo(expected.IsInvalid);
        }
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task Source_ThatAnswersOnlySynchronously_AnswersRequestsFromThoseMembers()
    {
        IProviderCredentials credentials = new SynchronousSource();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new Uri("https://github.com"));

        ProviderCredential scoped = await credentials.ForConnectionAsync(new(connection, ProviderAccessKind.Code, ["42"]), CancellationToken.None);
        ProviderCredential host = await credentials.ForOriginAsync(
            new("GitHub", new Uri("https://github.com/northwind/ledger"), ProviderAccessKind.Reviews), CancellationToken.None);
        credentials.Refused(scoped);

        await Assert.That(scoped.Grant).IsEqualTo(ProviderGrant.Workspace);
        await Assert.That(scoped.Secret).IsEqualTo("connection-secret");
        await Assert.That(host.Grant).IsEqualTo(ProviderGrant.Host);
        await Assert.That(host.Secret).IsEqualTo("host-secret");
    }

    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task ConnectionRequest_ComparesItsRepositoriesByValue()
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new Uri("https://github.com"));
        var request = new ProviderCredentialRequest(connection, ProviderAccessKind.Code, ["42", "43"]);

        await Assert.That(request).IsEqualTo(new ProviderCredentialRequest(connection, ProviderAccessKind.Code, ["42", "43"]));
        await Assert.That(request.GetHashCode()).IsEqualTo(new ProviderCredentialRequest(connection, ProviderAccessKind.Code, ["42", "43"]).GetHashCode());
        await Assert.That(request).IsNotEqualTo(new ProviderCredentialRequest(connection, ProviderAccessKind.Code, ["43", "42"]));
        await Assert.That(request).IsNotEqualTo(new ProviderCredentialRequest(connection, ProviderAccessKind.Discover, ["42", "43"]));
        await Assert.That(request).IsNotEqualTo(new ProviderCredentialRequest(connection, ProviderAccessKind.Code, []));
    }

    private sealed class SynchronousSource : IProviderCredentials
    {
        public ProviderCredential ForHost(string provider) => ProviderCredential.PersonalToken(provider, ProviderGrant.Host, "host-secret");

        public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
            ProviderCredential.PersonalToken(connection.Provider, ProviderGrant.Workspace, "connection-secret");

        public bool IsConfigured(string provider) => true;
    }
}
