using Epic.Database.Migrations;
using Epic.Database.Migrations.Migrations;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class IssuePublicationAcceptanceTests
{
    private static readonly ProviderRepositoryDto s_identity = new("github", "https://github.com/organization", "1442702952");
    private readonly IssueProviderProbe _probe = new();
    private Task<ReviewsScenario> Sut => CreateAsync(_probe);

    /// <summary>
    /// The author sees the repository and its readers first. The provider then receives the catalog identity, the
    /// confirmed visibility and the exact title and text, once, and the receipt survives a restart.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_AdmittedFinding_OpensOnceAndRetainsReceipt()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);

        FindingIssueTarget target = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueTarget>((service, token) =>
            service.GetTargetAsync(ReviewsScenario.Workspace, id, token));
        var command = new OpenFindingIssue(ReviewsScenario.Workspace, id, "issue-revision", Guid.NewGuid(),
            "Queue drops a request", "Exact **text**\r\n\r\nSelected evidence.", target.Visibility, target.NativeRepositoryId);

        // Act
        FindingIssueReceipt opened = await OpenAsync(scenario, command);

        // Assert
        await Assert.That(target).IsEqualTo(new FindingIssueTarget("organization/repository", new Uri("https://github.com/organization/repository"),
            RepositoryVisibility.Internal, true, s_identity.NativeRepositoryId));
        await Assert.That(opened.Status).IsEqualTo(FindingIssueStatus.Opened);
        await Assert.That(opened.Title).IsEqualTo(command.Title);
        await Assert.That(opened.Body).IsEqualTo(command.Body);
        await Assert.That(opened.OpenedAt).IsEqualTo(scenario.Clock.Now);
        await Assert.That(opened.Issue).IsEqualTo(new IssueReferenceDto(s_identity, 55, "6430608264", new Uri("https://github.com/organization/repository/issues/55")));
        (string Origin, ProviderRepositoryDto Repository, RepositoryVisibility Confirmed, IssueDraftDto Draft) sent = await Assert.That(_probe.Created).HasSingleItem();
        await Assert.That(sent.Origin).IsEqualTo("origin:github");
        await Assert.That(sent.Repository).IsEqualTo(s_identity);
        await Assert.That(sent.Confirmed).IsEqualTo(RepositoryVisibility.Internal);
        await Assert.That(sent.Draft).IsEqualTo(new IssueDraftDto(command.Title, command.Body));
        await scenario.RestartAsync();
        await Assert.That(await OpenAsync(scenario, command)).IsEqualTo(opened);
        await Assert.That(_probe.Created).HasSingleItem();
        Contracts.FindingDetail detail = (await scenario.FindingAsync(id))!;
        await Assert.That(detail.Issues.Single()).IsEqualTo(opened);
        FindingResponse original = await scenario.ExecuteAsync<IFindingService, FindingResponse>((store, token) => store.GetAsync(id, token).AsTask());
        await Assert.That(original.Detail!.Notes).IsEmpty();
    }

    /// <summary>
    /// Rejects a request confirmed for another repository before retaining a claim or contacting GitHub.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ConfirmedRepositoryChanged_RejectsBeforeClaimOrProviderRead()
    {
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id) with { ConfirmedRepositoryId = "24" };

        ReviewValidationException? rejection = await Assert.That(() => OpenAsync(scenario, command)).ThrowsExactly<ReviewValidationException>();
        await Assert.That(rejection!.Message).IsEqualTo("The repository has changed since this issue was prepared.");
        await Assert.That(_probe.TargetReads).IsEqualTo(0);
        await Assert.That(_probe.Created).IsEmpty();
        await Assert.That((await scenario.FindingAsync(id))!.Issues).IsEmpty();
    }

    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task FindFindingAsync_AdvertisesTheLinkedGitHubRepositoryWithoutCallingTheProvider()
    {
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        HostedRepository linked = scenario.Catalog.HostedRepositories.Single();

        Contracts.FindingDetail? github = await scenario.FindingAsync(id);
        scenario.Catalog.HostedRepositories = [linked with { Identity = s_identity with { Provider = "azure-devops" } }];
        Contracts.FindingDetail? otherProvider = await scenario.FindingAsync(id);
        scenario.Catalog.HostedRepositories = [linked with { Identity = null }];
        Contracts.FindingDetail? unresolved = await scenario.FindingAsync(id);
        scenario.Catalog.HostedRepositories = [];
        Contracts.FindingDetail? unlinked = await scenario.FindingAsync(id);

        await Assert.That(github!.HasLinkedGitHubRepository).IsTrue();
        await Assert.That(github.Summary.Scope.PullRequest).IsNull();
        await Assert.That(otherProvider!.HasLinkedGitHubRepository).IsFalse();
        await Assert.That(unresolved!.HasLinkedGitHubRepository).IsFalse();
        await Assert.That(unlinked!.HasLinkedGitHubRepository).IsFalse();
        await Assert.That(_probe.TargetReads).IsEqualTo(0);
    }

    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_OwnerTransfer_ReplaysTheOriginalReceiptAndDispatchesNewIssuesToTheCurrentOwner()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string original = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(original);

        // Act
        FindingIssueReceipt retained = await OpenAsync(scenario, command);

        // Assert
        HostedRepository pin = await Assert.That(scenario.Catalog.HostedRepositories).HasSingleItem();
        ProviderRepositoryDto moved = s_identity with { Organization = "https://github.com/new-owner" };
        scenario.Catalog.HostedRepositories = [pin with { RepositoryLocator = "new-owner/repository", Identity = moved }];
        await scenario.RestartAsync();

        await Assert.That(await OpenAsync(scenario, command)).IsEqualTo(retained);
        await Assert.That(() => OpenAsync(scenario, command with { Title = "Different title" })).ThrowsExactly<ReviewConflictException>();
        await Assert.That(_probe.Created).HasSingleItem();

        string second = await RegisterAsync(scenario, "transferred-revision");
        FindingIssueReceipt opened = await OpenAsync(scenario, Command(second) with { RevisionId = "transferred-revision" });
        await Assert.That(opened.Status).IsEqualTo(FindingIssueStatus.Opened);
        await Assert.That(_probe.Created[1].Repository).IsEqualTo(moved);
    }

    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_FreshWorkspace_PinsVerifiedRepositoryBeforeOpeningAnIssue()
    {
        // Arrange
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync((services, database) =>
        {
            services.AddWorkspacePersistence(database, WorkspaceAccess.Unrestricted);
            services.AddSingleton<IRepositoryIssueService>(_probe);
            services.AddSingleton<IGitOriginQueryService>(_probe);
        }, seedCatalog: false);
        var workspace = new WorkspaceAggregate(ReviewsScenario.Workspace, WorkspaceCatalogScope.OrganizationId, "fresh", "Fresh workspace");
        var repository = new GitRepository(ReviewsScenario.Repository, workspace.OrganizationId, RepositoryOrigin.Local, "REPO");
        workspace.AssignRepository(repository, "repo");

        // Act
        var actual = await scenario.ExecuteAsync<IWorkspaceRegistrationStorageService, bool>((storage, token) =>
            Task.FromResult(storage.TryRegister(workspace,
                new Dictionary<Guid, (string, string?)> { [repository.Id] = (Path.GetTempPath(), "REPO") }, token)));

        // Assert
        await Assert.That(actual).IsTrue();
        string id = await RegisterAsync(scenario);
        await Assert.That((await scenario.ExecuteAsync<IWorkspaceCatalogQueryService, RepositoryRegistration?>((catalog, token) =>
            Task.FromResult(catalog.FindRepository(repository.Id, token))))!.HostedRepositories).IsEmpty();

        await Assert.That(() => OpenAsync(scenario, Command(id))).ThrowsExactly<ReviewValidationException>();
        foreach ((string expectedId, RepositoryVisibility visibility, string message) in new[]
        {
            ("24", RepositoryVisibility.Internal, "Repository changed since this attempt."),
            (s_identity.NativeRepositoryId, RepositoryVisibility.Public, "Repository visibility changed since this attempt.")
        })
        {
            ReviewValidationException? rejection = await Assert.That(() =>
                scenario.ExecuteAsync<IFindingIssueService, FindingIssueTarget>((service, token) =>
                    service.GetTargetAsync(workspace.Id, id, token, expectedId, visibility))).ThrowsExactly<ReviewValidationException>();
            await Assert.That(rejection!.Message).IsEqualTo(message);
            await Assert.That((await scenario.FindingAsync(id))!.HasLinkedGitHubRepository).IsFalse();
        }

        FindingIssueTarget target = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueTarget>((service, token) =>
            service.GetTargetAsync(workspace.Id, id, token, s_identity.NativeRepositoryId, RepositoryVisibility.Internal));
        await Assert.That(target.Visibility).IsEqualTo(RepositoryVisibility.Internal);
        await Assert.That(_probe.Created).IsEmpty();
        await scenario.RestartAsync();
        RepositoryRegistration retained = (await scenario.ExecuteAsync<IWorkspaceCatalogQueryService, RepositoryRegistration?>((catalog, token) =>
            Task.FromResult(catalog.FindRepository(repository.Id, token))))!;
        await Assert.That((retained.HostedRepositories.Single()).Identity).IsEqualTo(s_identity);
        FindingIssueReceipt opened = await OpenAsync(scenario, Command(id));

        await Assert.That(opened.Status).IsEqualTo(FindingIssueStatus.Opened);
        await Assert.That((_probe.Created.Single()).Repository).IsEqualTo(s_identity);
    }

    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_AcknowledgedReceiptForSupersededRevision_ReplaysWithoutDispatch()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        await RegisterAsync(scenario, "second-revision");
        await RegisterAsync(scenario, "third-revision");
        await SetCurrentRevisionAsync(scenario, id, "second-revision");
        OpenFindingIssue command = Command(id) with { RevisionId = "second-revision" };
        FindingIssueReceipt opened = await OpenAsync(scenario, command);

        await SetCurrentRevisionAsync(scenario, id, "third-revision");

        // Act
        await scenario.RestartAsync();

        // Assert
        await Assert.That(opened.Status).IsEqualTo(FindingIssueStatus.Opened);
        await Assert.That(await OpenAsync(scenario, command)).IsEqualTo(opened);
        await Assert.That(() =>
            OpenAsync(scenario, command with { WorkspaceId = ReviewsScenario.ForeignWorkspace })).ThrowsExactly<ReviewNotFoundException>();
        await Assert.That(() => OpenAsync(scenario, command with { Body = "Changed text" })).ThrowsExactly<ReviewConflictException>();
        await Assert.That(() => OpenAsync(scenario, command with { OperationKey = Guid.NewGuid() })).ThrowsExactly<ReviewConflictException>();
        await Assert.That(_probe.Created).HasSingleItem();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_IssuePreviewDatabase_RetainsOriginalReceiptAndDoesNotPublishAgain(bool alreadyUtc)
    {
        // Arrange
        var oldProvider = new IssueProviderProbe();
        await using ReviewsScenario source = await CreateAsync(oldProvider);
        string id = await RegisterAsync(source);
        OpenFindingIssue command = Command(id);

        // Act
        FindingIssueReceipt opened = await OpenAsync(source, command);

        // Assert
        await Assert.That(oldProvider.Created).HasSingleItem();
        await using EpicDbContext sourceDb = EpicDbContextFactory.Create(source.DatabasePath);
        string fingerprint = await ReadFingerprintAsync(sourceDb, source.Token);

        var provider = new IssueProviderProbe();
        await using ReviewsScenario updated = await CreateAsync(provider,
            (path, token) => ArrangePreviewAsync(path, source.DatabasePath, alreadyUtc, token));
        await EpicDatabaseMigrator.ApplyAsync(updated.DatabasePath, updated.Token);

        await Assert.That(await OpenAsync(updated, command)).IsEqualTo(opened);
        await Assert.That(provider.Created).IsEmpty();
        await using EpicDbContext updatedDb = EpicDbContextFactory.Create(updated.DatabasePath);
        await Assert.That(await updatedDb.Database.GetAppliedMigrationsAsync(updated.Token)).IsEquivalentTo(updatedDb.Database.GetMigrations(), CollectionOrdering.Matching);
        await Assert.That(await ReadFingerprintAsync(updatedDb, updated.Token)).IsEqualTo(fingerprint);
        await Assert.That(await updatedDb.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM pragma_foreign_key_check").ToListAsync(updated.Token)).IsEmpty();
    }

    private static Task<string> ReadFingerprintAsync(EpicDbContext db, CancellationToken cancellationToken) =>
        db.Database.SqlQueryRaw<string>("SELECT hex(RequestFingerprint) AS Value FROM FindingIssuePublications").SingleAsync(cancellationToken);

    private static async Task ArrangePreviewAsync(string path, string source, bool alreadyUtc, CancellationToken cancellationToken)
    {
        // 87c88c1 prepared Baseline + Issue; 9eda3d1 then applied the UTC upgrade. This fixture seeds no legacy text timestamps.
        const string baseline = "20261114183144_ConsolidatedBaseline";
        const string preview = "20261116212904_AddFindingIssuePublications";
        const string utc = _20261119120319_StoreReviewTimesInUtc.Id;
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.OpenConnectionAsync(cancellationToken);
        await db.GetService<IMigrator>().MigrateAsync(baseline, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(path, ReviewsScenario.Repository, hasOwnership: false, workspace: ReviewsScenario.Workspace,
            cancellationToken: cancellationToken);
        string provider = db.Database.ProviderName!;
        IMigrationsSqlGenerator generator = db.GetService<IMigrationsSqlGenerator>();
        var issueBuilder = new MigrationBuilder(provider);
        _20261119120320_AddFindingIssuePublications.BuildIssueTable(issueBuilder);
        foreach (MigrationCommand command in generator.Generate(issueBuilder.Operations))
        {
            await db.Database.ExecuteSqlRawAsync(command.CommandText, cancellationToken);
        }
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({preview}, {"11.0.0"})", cancellationToken);

        // Use a production-written, synthetic receipt and populate the old schema, not a relabeled new database.
        await db.Database.ExecuteSqlAsync($"ATTACH DATABASE {source} AS source", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO ContentRevisions (RepositoryId, RevisionId, ReferenceJson, EvidenceSchemaVersion, ContentJson,
                DigestSha256, RepositoryKey, Severity, ShortDescription, Title, ReportBytes)
            SELECT RepositoryId, RevisionId, ReferenceJson, EvidenceSchemaVersion, ContentJson,
                DigestSha256, RepositoryKey, Severity, ShortDescription, Title, ReportBytes FROM source.ContentRevisions;
            INSERT INTO Findings (FindingId,OwnerReference,SourceFlagId,InitialRevisionId,RepositoryId,CurrentRevisionId,
                CreatedUtcTicks,UpdatedUtcTicks,CreatedOffsetMinutes,UpdatedOffsetMinutes,Version,PullRequestId)
                SELECT FindingId,OwnerReference,SourceFlagId,InitialRevisionId,RepositoryId,CurrentRevisionId,
                    CreatedUtc,UpdatedUtc,0,0,Version,PullRequestId FROM source.Findings;
            INSERT INTO FindingDisplayNumbers SELECT * FROM source.FindingDisplayNumbers;
            INSERT INTO FindingIssuePublications SELECT * FROM source.FindingIssuePublications;
            DETACH DATABASE source;
            """, cancellationToken);

        if (alreadyUtc)
        {
            IMigrationsAssembly assembly = db.GetService<IMigrationsAssembly>();
            Migration historical = assembly.CreateMigration(assembly.Migrations[utc], provider);
            var oldUtc = new MigrationBuilder(provider);
            _20261119120319_StoreReviewTimesInUtc.BuildAtomicUpgrade(oldUtc);
            foreach (MigrationCommand command in generator.Generate(oldUtc.Operations, EpicDatabaseMigrator.ReadMigrationModel(db, historical)))
            {
                // Include the old SQLite provider's transaction-suppressed foreign key commands to build the historical shape.
                await db.Database.ExecuteSqlRawAsync(command.CommandText, cancellationToken);
            }
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({utc}, {"11.0.0"})", cancellationToken);
        }

        await Assert.That(await db.Database.GetAppliedMigrationsAsync(cancellationToken)).IsEquivalentTo(alreadyUtc ? new[] { baseline, preview, utc } : new[] { baseline, preview }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Changed content cannot reuse an operation key or obtain another provider write.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ReusedKeyWithChangedContent_RejectsBeforeSecondDispatch()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id);
        await OpenAsync(scenario, command);

        // Act
        Func<Task> act = () => OpenAsync(scenario, command with { Title = "Another title" });

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewConflictException>();
        await Assert.That(() => OpenAsync(scenario, command with { ConfirmedVisibility = RepositoryVisibility.Public })).ThrowsExactly<ReviewConflictException>();

        await Assert.That(_probe.Created).HasSingleItem();
    }

    /// <summary>
    /// A Finding keeps one opened issue: another operation key is refused before it reaches the provider.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_FindingWithAnOpenedIssue_RejectsAnotherKeyWithoutDispatch()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        await OpenAsync(scenario, Command(id));

        // Act
        Func<Task> act = () => OpenAsync(scenario, Command(id));

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("already has an issue", StringComparison.Ordinal);
        await Assert.That(_probe.Created).HasSingleItem();
        await Assert.That((await scenario.FindingAsync(id))!.Issues).HasSingleItem();
    }

    /// <summary>
    /// Foreign scope, a superseded revision, an unusable draft and a repository without one resolved provider
    /// identity never reach a provider.
    /// </summary>
    [Test]
    [Arguments("workspace")]
    [Arguments("revision")]
    [Arguments("blank-title")]
    [Arguments("title-lines")]
    [Arguments("title-length")]
    [Arguments("body-length")]
    [Arguments("no-identity")]
    [Arguments("two-identities")]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_InvalidScopeDraftOrRepository_RejectsWithoutDispatch(string invalid)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        scenario.Catalog.HostedRepositories = invalid switch
        {
            "no-identity" => [new HostedRepository(Guid.NewGuid(), "organization/repository", null)],
            "two-identities" => [.. scenario.Catalog.HostedRepositories, new HostedRepository(Guid.NewGuid(), "other/repository", s_identity with { NativeRepositoryId = "2" })],
            _ => scenario.Catalog.HostedRepositories
        };
        OpenFindingIssue command = Command(id) with
        {
            WorkspaceId = invalid == "workspace" ? ReviewsScenario.ForeignWorkspace : ReviewsScenario.Workspace,
            RevisionId = invalid == "revision" ? "other-revision" : "issue-revision",
            Title = invalid switch
            {
                "blank-title" => " ",
                "title-lines" => "Two\nlines",
                "title-length" => new string('t', 257),
                _ => "Queue drops a request"
            },
            Body = invalid == "body-length" ? new string('b', 65537) : "Text"
        };

        // A Finding outside the workspace does not exist for the caller, a superseded revision conflicts with
        // what is retained, and everything else is invalid input.
        Type expected = invalid switch
        {
            "workspace" => typeof(ReviewNotFoundException),
            "revision" => typeof(ReviewConflictException),
            _ => typeof(ReviewValidationException)
        };

        // Act
        Func<Task> act = () => OpenAsync(scenario, command);

        // Assert
        Exception error = (await Assert.That(act).Throws<Exception>())!;

        await Assert.That(error.GetType()).IsEqualTo(expected);
        await Assert.That(_probe.Created).IsEmpty();
        await Assert.That(_probe.TargetReads).IsEqualTo(0);
        await Assert.That((await scenario.FindingAsync(id))!.Issues).IsEmpty();
    }

    /// <summary>
    /// Losing a provider response retains uncertainty and blocks redispatch of the same key, also after a restart.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ProviderResponseLost_BlocksDuplicateAcrossRestart()
    {
        // Arrange
        _probe.Failure = new PullRequestAccessException("Response lost.", PullRequestFailureKind.Unavailable) { WriteMayHaveCompleted = true };
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id);

        // Act
        FindingIssueReceipt uncertain = await OpenAsync(scenario, command);

        // Assert
        await Assert.That(uncertain.Status).IsEqualTo(FindingIssueStatus.Uncertain);
        await Assert.That(uncertain.Issue).IsNull();
        await Assert.That(uncertain.Message).DoesNotContain("Response lost", StringComparison.Ordinal);
        await scenario.RestartAsync();
        _probe.Failure = null;
        await Assert.That(await OpenAsync(scenario, command)).IsEqualTo(uncertain);
        await Assert.That(_probe.Created).HasSingleItem();
        await Assert.That((await scenario.FindingAsync(id))!.Issues.Single()).IsEqualTo(uncertain);
    }

    /// <summary>
    /// A refusal the provider reports before writing is retained with its message, and the same operation may
    /// be sent again once the cause is gone.
    /// </summary>
    [Test]
    [Arguments(PullRequestFailureKind.Permission)]
    [Arguments(PullRequestFailureKind.StaleRevision)]
    [Arguments(PullRequestFailureKind.UnsupportedOperation)]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ProviderRefusal_IsRetainedAndAllowsAnExplicitRetry(PullRequestFailureKind kind)
    {
        // Arrange
        _probe.Failure = new PullRequestAccessException("The provider refused.", kind);
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id);

        FindingIssueReceipt rejected = await OpenAsync(scenario, command);
        _probe.Failure = null;

        // Act
        FindingIssueReceipt opened = await OpenAsync(scenario, command);

        // Assert
        await Assert.That(rejected.Status).IsEqualTo(FindingIssueStatus.Rejected);
        await Assert.That(rejected.Message).IsEqualTo("The provider refused.");
        await Assert.That(opened.Status).IsEqualTo(FindingIssueStatus.Opened);
        await Assert.That(_probe.Created.Count).IsEqualTo(2);
        await Assert.That((await scenario.FindingAsync(id))!.Issues.Single()).IsEqualTo(opened);
    }

    /// <summary>
    /// An uncertain provider write reserves the Finding across operation keys.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_UncertainAttempt_BlocksANewKey()
    {
        // Arrange
        _probe.Failure = new PullRequestAccessException("Response lost.", PullRequestFailureKind.Unavailable) { WriteMayHaveCompleted = true };
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        FindingIssueReceipt uncertain = await OpenAsync(scenario, Command(id));
        _probe.Failure = null;

        // Act
        Func<Task> act = () => OpenAsync(scenario, Command(id));

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewConflictException>();

        await Assert.That(uncertain.Status).IsEqualTo(FindingIssueStatus.Uncertain);
        await Assert.That(_probe.Created).HasSingleItem();
        await Assert.That((await scenario.FindingAsync(id))!.Issues).HasSingleItem();
    }

    /// <summary>
    /// A receipt that names another repository means an issue exists somewhere unexpected: the attempt is
    /// uncertain, never opened.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ReceiptForAnotherRepository_IsRetainedAsUncertain()
    {
        // Arrange
        _probe.Answer = repository => new IssueReferenceDto(repository with { NativeRepositoryId = "999" }, 55, "1", new Uri("https://github.com/other/repository/issues/55"));
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);

        // Act
        FindingIssueReceipt receipt = await OpenAsync(scenario, Command(id));

        // Assert
        await Assert.That(receipt.Status).IsEqualTo(FindingIssueStatus.Uncertain);
        await Assert.That(receipt.Issue).IsNull();
    }

    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_CallerCancelsBeforeDispatch_ReleasesClaimForRetry()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        _probe.BeforeDispatch = caller.Cancel;
        OpenFindingIssue command = Command(id);

        // Act
        FindingIssueReceipt rejected = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueReceipt>((service, _) =>
            service.OpenAsync(command, caller.Token));

        // Assert
        await Assert.That(rejected.Status).IsEqualTo(FindingIssueStatus.Rejected);
        await Assert.That(_probe.Created).IsEmpty();
        await Assert.That((await scenario.FindingAsync(id))!.Issues.Single()).IsEqualTo(rejected);
        _probe.BeforeDispatch = null;
        FindingIssueReceipt opened = await OpenAsync(scenario, command);
        await Assert.That(opened.Status).IsEqualTo(FindingIssueStatus.Opened);
        await Assert.That(_probe.Created).HasSingleItem();
    }

    /// <summary>
    /// An issue the provider acknowledged is retained although the caller cancelled right after the dispatch.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_CallerCancelsAfterDispatch_StillRetainsTheOpenedIssue()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        _probe.AfterDispatch = caller.Cancel;
        OpenFindingIssue command = Command(id);

        // Act
        FindingIssueReceipt opened = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueReceipt>((service, _) => service.OpenAsync(command, caller.Token));

        // Assert
        await Assert.That(caller.IsCancellationRequested).IsTrue();
        await Assert.That(opened.Status).IsEqualTo(FindingIssueStatus.Opened);
        await Assert.That((await scenario.FindingAsync(id))!.Issues.Single()).IsEqualTo(opened);
        await Assert.That(_probe.Created).HasSingleItem();
    }

    /// <summary>
    /// The target read answers only inside the workspace and only for a repository with one resolved identity.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task GetTargetAsync_ForeignWorkspaceOrUnresolvedRepository_ReadsNothingFromTheProvider(bool foreignWorkspace)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);
        if (!foreignWorkspace)
        {
            scenario.Catalog.HostedRepositories = [];
        }

        // Act
        Func<Task> act = () => scenario.ExecuteAsync<IFindingIssueService, FindingIssueTarget>((service, token) =>
            service.GetTargetAsync(foreignWorkspace ? ReviewsScenario.ForeignWorkspace : ReviewsScenario.Workspace, id, token));

        // Assert
        Exception error = (await Assert.That(act).Throws<Exception>())!;

        await Assert.That(error.GetType()).IsEqualTo(foreignWorkspace ? typeof(ReviewNotFoundException) : typeof(ReviewValidationException));
        await Assert.That(_probe.TargetReads).IsEqualTo(0);
    }

    /// <summary>
    /// A second key must be refused while the first provider call is still in flight.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ClaimArrivesBeforeFreshDraft_DispatchesOnlyOnce()
    {
        // Arrange
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _probe.AfterDispatch = () => reached.TrySetResult();
        _probe.WaitForResponse = release.Task;
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario);

        // Act
        OpenFindingIssue original = Command(id);
        Task<FindingIssueReceipt> first = OpenAsync(scenario, original);

        // Assert
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            _probe.Visibility = RepositoryVisibility.Public;
            FindingIssueTarget target = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueTarget>((service, token) =>
                service.GetTargetAsync(ReviewsScenario.Workspace, id, token));
            OpenFindingIssue replacement = original with
            {
                OperationKey = Guid.NewGuid(),
                Title = "Revised issue title",
                ConfirmedVisibility = target.Visibility,
                ConfirmedRepositoryId = target.NativeRepositoryId
            };
            await Assert.That(() => OpenAsync(scenario, replacement)).ThrowsExactly<ReviewConflictException>();
            await Assert.That(_probe.Created).HasSingleItem();
        }
        finally
        {
            release.TrySetResult();
            await first;
        }

        await Assert.That((await first).Status).IsEqualTo(FindingIssueStatus.Opened);
    }

    /// <summary>
    /// A failed local receipt update after dispatch leaves the original claim available for reconciliation.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OpenAsync_ReceiptSaveFailsAfterDispatch_PreservesUncertainty(bool deadlineExpired)
    {
        // Arrange
        await using ReviewsScenario scenario = await CreateAsync(_probe, deadlineExpired: deadlineExpired);
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id);
        if (!deadlineExpired)
        {
            await using Epic.Reviews.Data.Sql.ReviewsDbContext db = scenario.OpenContext();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER fail_issue_receipt BEFORE UPDATE ON FindingIssuePublications
                BEGIN SELECT RAISE(ABORT, 'receipt write refused'); END;
                """, scenario.Token);
        }

        // Act
        Func<Task> act = () => OpenAsync(scenario, command);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        FindingIssueReceipt retainedReceipt = await OpenAsync(scenario, command);
        await Assert.That(retainedReceipt.Status).IsEqualTo(FindingIssueStatus.Uncertain);
        await Assert.That(retainedReceipt.RepositoryUrl).IsEqualTo(new Uri("https://github.com/organization/repository"));
        await Assert.That(() => OpenAsync(scenario, Command(id))).ThrowsExactly<ReviewConflictException>();
        await Assert.That(_probe.Created).HasSingleItem();
    }

    private static OpenFindingIssue Command(string findingId) =>
        new(ReviewsScenario.Workspace, findingId, "issue-revision", Guid.NewGuid(), "Queue drops a request", "Text",
            RepositoryVisibility.Internal, s_identity.NativeRepositoryId);

    private static Task<FindingIssueReceipt> OpenAsync(ReviewsScenario scenario, OpenFindingIssue command) =>
        scenario.ExecuteAsync<IFindingIssueService, FindingIssueReceipt>((service, token) => service.OpenAsync(command, token));

    private static async Task<ReviewsScenario> CreateAsync(IssueProviderProbe probe, Func<string, CancellationToken, Task>? arrangeDatabase = null,
        bool deadlineExpired = false)
    {
        ReviewsScenario scenario = await ReviewsScenario.CreateAsync((services, _) =>
        {
            services.AddSingleton<IRepositoryIssueService>(probe);
            services.AddSingleton<IGitOriginQueryService>(probe);
            if (deadlineExpired)
            {
                services.AddSingleton<IFindingIssuePublicationStorage>(provider => new ExpiredReceiptStore(
                    ActivatorUtilities.CreateInstance<Epic.Reviews.Data.Sql.SqliteFindingIssuePublicationStorage>(provider)));
            }
        }, arrangeDatabase: arrangeDatabase);
        scenario.Catalog.HostedRepositories = [new HostedRepository(Guid.NewGuid(), "organization/repository", s_identity)];
        return scenario;
    }

    private sealed class ExpiredReceiptStore(IFindingIssuePublicationStorage storage) : IFindingIssuePublicationStorage
    {
        public Task<FindingIssueReceipt?> FindReplayAsync(OpenFindingIssue command, ProviderRepositoryDto repository, CancellationToken cancellationToken) =>
            storage.FindReplayAsync(command, repository, cancellationToken);

        public Task<FindingIssueClaim> ClaimAsync(OpenFindingIssue command, ProviderRepositoryDto repository, CancellationToken cancellationToken, Uri? repositoryUrl = null) =>
            storage.ClaimAsync(command, repository, cancellationToken, repositoryUrl);

        public Task<FindingIssueReceipt> CompleteAsync(FindingIssueReceipt receipt, CancellationToken cancellationToken) =>
            Task.FromCanceled<FindingIssueReceipt>(new CancellationToken(canceled: true));
    }

    private static async Task SetCurrentRevisionAsync(ReviewsScenario scenario, string findingId, string revisionId)
    {
        await using Epic.Reviews.Data.Sql.ReviewsDbContext db = scenario.OpenContext();
        await Assert.That(await db.Database.ExecuteSqlAsync(
            $"UPDATE Findings SET CurrentRevisionId = {revisionId}, Version = Version + 1 WHERE FindingId = {findingId}", scenario.Token)).IsEqualTo(1);
    }

    private static async Task<string> RegisterAsync(ReviewsScenario scenario, string revisionId = "issue-revision")
    {
        var request = new RegisterFindingRequest("issue-finding-" + revisionId, "Concern", "Consequence", "owner", "REPO", revisionId, 1,
            "High", "", ReviewsScenario.Repository, new(CodeExcerpts: [new(new("REPO", "head", "src/file.cs", "2-5"),
                "two\r\nthree\r\nfour\r\nfive", "primary")]), PullRequest: null);
        FindingResponse finding = await scenario.ExecuteAsync<IFindingService, FindingResponse>((service, token) => service.RegisterAsync(request, token).AsTask());
        return finding.Id;
    }

    private sealed class IssueProviderProbe : IRepositoryIssueService, IGitOriginQueryService
    {
        internal List<(string Origin, ProviderRepositoryDto Repository, RepositoryVisibility Confirmed, IssueDraftDto Draft)> Created { get; } = [];
        internal int TargetReads { get; private set; }
        internal RepositoryVisibility Visibility { get; set; } = RepositoryVisibility.Internal;
        internal Exception? Failure { get; set; }
        internal Func<ProviderRepositoryDto, IssueReferenceDto>? Answer { get; set; }
        internal Task WaitForResponse { get; set; } = Task.CompletedTask;
        internal Action? BeforeDispatch { get; set; }
        internal Action? AfterDispatch { get; set; }

        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) => Task.FromResult("origin:github");

        public Task<IssueTargetDto> ResolveTargetAsync(string origin, CancellationToken cancellationToken) =>
            GetTargetAsync(origin, s_identity, cancellationToken);

        public Task<IssueTargetDto> GetTargetAsync(string origin, ProviderRepositoryDto repository, CancellationToken cancellationToken)
        {
            TargetReads++;
            return Task.FromResult(new IssueTargetDto(repository, Visibility, true, new Uri("https://github.com/organization/repository")));
        }

        public async Task<IssueReferenceDto> CreateAsync(string origin, ProviderRepositoryDto repository, RepositoryVisibility confirmedVisibility,
            IssueDraftDto draft, CancellationToken cancellationToken)
        {
            BeforeDispatch?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            Created.Add((origin, repository, confirmedVisibility, draft));
            AfterDispatch?.Invoke();
            await WaitForResponse.WaitAsync(cancellationToken);
            if (Failure is { } failure)
            {
                throw failure;
            }
            return Answer?.Invoke(repository)
                ?? new IssueReferenceDto(repository, 55, "6430608264", new Uri("https://github.com/organization/repository/issues/55"));
        }
    }
}
