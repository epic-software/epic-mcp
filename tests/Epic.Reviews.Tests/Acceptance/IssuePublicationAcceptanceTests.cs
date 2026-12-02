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
using Xunit;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class IssuePublicationAcceptanceTests
{
    private static readonly ProviderRepositoryDto s_identity = new("github", "https://github.com/organization", "1442702952");

    /// <summary>
    /// The author sees the repository and its readers first. The provider then receives the catalog identity, the
    /// confirmed visibility and the exact title and text, once, and the receipt survives a restart.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_AdmittedFinding_OpensOnceAndRetainsReceipt()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);

        FindingIssueTarget target = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueTarget>((service, token) =>
            service.GetTargetAsync(ReviewsScenario.Workspace, id, token));
        var command = new OpenFindingIssue(ReviewsScenario.Workspace, id, "issue-revision", Guid.NewGuid(),
            "Queue drops a request", "Exact **text**\r\n\r\nSelected evidence.", target.Visibility);
        FindingIssueReceipt opened = await OpenAsync(scenario, command);

        Assert.Equal(new FindingIssueTarget("organization/repository", new Uri("https://github.com/organization/repository"), RepositoryVisibility.Internal, true), target);
        Assert.Equal(FindingIssueStatus.Opened, opened.Status);
        Assert.Equal(command.Title, opened.Title);
        Assert.Equal(command.Body, opened.Body);
        Assert.Equal(scenario.Clock.Now, opened.OpenedAt);
        Assert.Equal(new IssueReferenceDto(s_identity, 55, "6430608264", new Uri("https://github.com/organization/repository/issues/55")), opened.Issue);
        (string Origin, ProviderRepositoryDto Repository, RepositoryVisibility Confirmed, IssueDraftDto Draft) sent = Assert.Single(probe.Created);
        Assert.Equal("origin:github", sent.Origin);
        Assert.Equal(s_identity, sent.Repository);
        Assert.Equal(RepositoryVisibility.Internal, sent.Confirmed);
        Assert.Equal(new IssueDraftDto(command.Title, command.Body), sent.Draft);
        await scenario.RestartAsync();
        Assert.Equal(opened, await OpenAsync(scenario, command));
        Assert.Single(probe.Created);
        Contracts.FindingDetail detail = (await scenario.FindingAsync(id))!;
        Assert.Equal(opened, Assert.Single(detail.Issues));
        FindingResponse original = (await scenario.ExecuteAsync<IFindingService, FindingResponse?>((store, token) => store.GetAsync(id, token).AsTask()))!;
        Assert.Empty(original.Detail!.Notes);
    }

    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_OwnerTransfer_ReplaysTheOriginalReceiptAndDispatchesNewIssuesToTheCurrentOwner()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string original = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(original);
        FindingIssueReceipt retained = await OpenAsync(scenario, command);
        HostedRepository pin = Assert.Single(scenario.Catalog.HostedRepositories);
        ProviderRepositoryDto moved = s_identity with { Organization = "https://github.com/new-owner" };
        scenario.Catalog.HostedRepositories = [pin with { RepositoryLocator = "new-owner/repository", Identity = moved }];
        await scenario.RestartAsync();

        Assert.Equal(retained, await OpenAsync(scenario, command));
        await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, command with { Title = "Different title" }));
        Assert.Single(probe.Created);

        string second = await RegisterAsync(scenario, "transferred-revision");
        FindingIssueReceipt opened = await OpenAsync(scenario, Command(second) with { RevisionId = "transferred-revision" });
        Assert.Equal(FindingIssueStatus.Opened, opened.Status);
        Assert.Equal(moved, probe.Created[1].Repository);
    }

    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_FreshWorkspace_PinsVerifiedRepositoryBeforeOpeningAnIssue()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync((services, database) =>
        {
            services.AddWorkspacePersistence(database, WorkspaceAccess.Unrestricted);
            services.AddSingleton<IRepositoryIssueService>(probe);
            services.AddSingleton<IGitOriginQueryService>(probe);
        });
        var workspace = new WorkspaceAggregate(ReviewsScenario.Workspace, WorkspaceCatalogScope.OrganizationId, "fresh", "Fresh workspace");
        var repository = new GitRepository(ReviewsScenario.Repository, workspace.OrganizationId, RepositoryOrigin.Local, "REPO");
        workspace.AssignRepository(repository, "repo");
        Assert.True(await scenario.ExecuteAsync<IWorkspaceRegistrationStorageService, bool>((storage, token) =>
            Task.FromResult(storage.TryRegister(workspace,
                new Dictionary<Guid, (string, string?)> { [repository.Id] = (Path.GetTempPath(), "REPO") }, token))));
        string id = await RegisterAsync(scenario);
        Assert.Empty((await scenario.ExecuteAsync<IWorkspaceCatalogQueryService, RepositoryRegistration?>((catalog, token) =>
            Task.FromResult(catalog.FindRepository(repository.Id, token))))!.HostedRepositories);

        await Assert.ThrowsAsync<ReviewValidationException>(() => OpenAsync(scenario, Command(id)));
        FindingIssueTarget target = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueTarget>((service, token) =>
            service.GetTargetAsync(workspace.Id, id, token));
        Assert.Equal(RepositoryVisibility.Internal, target.Visibility);
        Assert.Empty(probe.Created);
        await scenario.RestartAsync();
        RepositoryRegistration retained = (await scenario.ExecuteAsync<IWorkspaceCatalogQueryService, RepositoryRegistration?>((catalog, token) =>
            Task.FromResult(catalog.FindRepository(repository.Id, token))))!;
        Assert.Equal(s_identity, Assert.Single(retained.HostedRepositories).Identity);
        FindingIssueReceipt opened = await OpenAsync(scenario, Command(id));

        Assert.Equal(FindingIssueStatus.Opened, opened.Status);
        Assert.Equal(s_identity, Assert.Single(probe.Created).Repository);
    }

    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_AcknowledgedReceiptForSupersededRevision_ReplaysWithoutDispatch()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        await RegisterAsync(scenario, "second-revision");
        await RegisterAsync(scenario, "third-revision");
        await SetCurrentRevisionAsync(scenario, id, "second-revision");
        OpenFindingIssue command = Command(id) with { RevisionId = "second-revision" };
        FindingIssueReceipt opened = await OpenAsync(scenario, command);

        await SetCurrentRevisionAsync(scenario, id, "third-revision");
        await scenario.RestartAsync();

        Assert.Equal(FindingIssueStatus.Opened, opened.Status);
        Assert.Equal(opened, await OpenAsync(scenario, command));
        await Assert.ThrowsAsync<ReviewNotFoundException>(() =>
            OpenAsync(scenario, command with { WorkspaceId = ReviewsScenario.ForeignWorkspace }));
        await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, command with { Body = "Changed text" }));
        await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, command with { OperationKey = Guid.NewGuid() }));
        Assert.Single(probe.Created);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_IssuePreviewDatabase_RetainsOriginalReceiptAndDoesNotPublishAgain(bool alreadyUtc)
    {
        var oldProvider = new IssueProviderProbe();
        await using ReviewsScenario source = await CreateAsync(oldProvider);
        string id = await RegisterAsync(source);
        OpenFindingIssue command = Command(id);
        FindingIssueReceipt opened = await OpenAsync(source, command);
        Assert.Single(oldProvider.Created);
        await using EpicDbContext sourceDb = EpicDbContextFactory.Create(source.DatabasePath);
        string fingerprint = await ReadFingerprintAsync(sourceDb, source.Token);

        var provider = new IssueProviderProbe();
        await using ReviewsScenario updated = await CreateAsync(provider,
            (path, token) => ArrangePreviewAsync(path, source.DatabasePath, alreadyUtc, token));
        await EpicDatabaseMigrator.ApplyAsync(updated.DatabasePath, updated.Token);

        Assert.Equal(opened, await OpenAsync(updated, command));
        Assert.Empty(provider.Created);
        await using EpicDbContext updatedDb = EpicDbContextFactory.Create(updated.DatabasePath);
        Assert.Equal(updatedDb.Database.GetMigrations(), await updatedDb.Database.GetAppliedMigrationsAsync(updated.Token));
        Assert.Equal(fingerprint, await ReadFingerprintAsync(updatedDb, updated.Token));
        Assert.Empty(await updatedDb.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM pragma_foreign_key_check").ToListAsync(updated.Token));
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
            INSERT INTO ContentRevisions SELECT * FROM source.ContentRevisions;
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

        Assert.Equal(alreadyUtc ? new[] { baseline, preview, utc } : new[] { baseline, preview },
            await db.Database.GetAppliedMigrationsAsync(cancellationToken));
    }

    /// <summary>
    /// Changed content cannot reuse an operation key or obtain another provider write.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ReusedKeyWithChangedContent_RejectsBeforeSecondDispatch()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id);
        await OpenAsync(scenario, command);

        await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, command with { Title = "Another title" }));
        await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, command with { ConfirmedVisibility = RepositoryVisibility.Public }));

        Assert.Single(probe.Created);
    }

    /// <summary>
    /// A Finding keeps one opened issue: another operation key is refused before it reaches the provider.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_FindingWithAnOpenedIssue_RejectsAnotherKeyWithoutDispatch()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        await OpenAsync(scenario, Command(id));

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, Command(id)));

        Assert.Contains("already has an issue", error.Message, StringComparison.Ordinal);
        Assert.Single(probe.Created);
        Assert.Single((await scenario.FindingAsync(id))!.Issues);
    }

    /// <summary>
    /// Foreign scope, a superseded revision, an unusable draft and a repository without one resolved provider
    /// identity never reach a provider.
    /// </summary>
    [Theory]
    [InlineData("workspace")]
    [InlineData("revision")]
    [InlineData("blank-title")]
    [InlineData("title-lines")]
    [InlineData("title-length")]
    [InlineData("body-length")]
    [InlineData("no-identity")]
    [InlineData("two-identities")]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_InvalidScopeDraftOrRepository_RejectsWithoutDispatch(string invalid)
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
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
        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => OpenAsync(scenario, command));

        Assert.IsType(expected, error);
        Assert.Empty(probe.Created);
        Assert.Equal(0, probe.TargetReads);
        Assert.Empty((await scenario.FindingAsync(id))!.Issues);
    }

    /// <summary>
    /// Losing a provider response retains uncertainty and blocks redispatch of the same key, also after a restart.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ProviderResponseLost_BlocksDuplicateAcrossRestart()
    {
        var probe = new IssueProviderProbe
        {
            Failure = new PullRequestAccessException("Response lost.", PullRequestFailureKind.Unavailable) { WriteMayHaveCompleted = true }
        };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id);

        FindingIssueReceipt uncertain = await OpenAsync(scenario, command);

        Assert.Equal(FindingIssueStatus.Uncertain, uncertain.Status);
        Assert.Null(uncertain.Issue);
        Assert.DoesNotContain("Response lost", uncertain.Message, StringComparison.Ordinal);
        await scenario.RestartAsync();
        probe.Failure = null;
        Assert.Equal(uncertain, await OpenAsync(scenario, command));
        Assert.Single(probe.Created);
        Assert.Equal(uncertain, Assert.Single((await scenario.FindingAsync(id))!.Issues));
    }

    /// <summary>
    /// A refusal the provider reports before writing is retained with its message, and the same operation may
    /// be sent again once the cause is gone.
    /// </summary>
    [Theory]
    [InlineData(PullRequestFailureKind.Permission)]
    [InlineData(PullRequestFailureKind.StaleRevision)]
    [InlineData(PullRequestFailureKind.UnsupportedOperation)]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ProviderRefusal_IsRetainedAndAllowsAnExplicitRetry(PullRequestFailureKind kind)
    {
        var probe = new IssueProviderProbe { Failure = new PullRequestAccessException("The provider refused.", kind) };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id);

        FindingIssueReceipt rejected = await OpenAsync(scenario, command);
        probe.Failure = null;
        FindingIssueReceipt opened = await OpenAsync(scenario, command);

        Assert.Equal(FindingIssueStatus.Rejected, rejected.Status);
        Assert.Equal("The provider refused.", rejected.Message);
        Assert.Equal(FindingIssueStatus.Opened, opened.Status);
        Assert.Equal(2, probe.Created.Count);
        Assert.Equal(opened, Assert.Single((await scenario.FindingAsync(id))!.Issues));
    }

    /// <summary>
    /// An uncertain provider write reserves the Finding across operation keys.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_UncertainAttempt_BlocksANewKey()
    {
        var probe = new IssueProviderProbe
        {
            Failure = new PullRequestAccessException("Response lost.", PullRequestFailureKind.Unavailable) { WriteMayHaveCompleted = true }
        };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        FindingIssueReceipt uncertain = await OpenAsync(scenario, Command(id));
        probe.Failure = null;

        await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, Command(id)));

        Assert.Equal(FindingIssueStatus.Uncertain, uncertain.Status);
        Assert.Single(probe.Created);
        Assert.Single((await scenario.FindingAsync(id))!.Issues);
    }

    /// <summary>
    /// A receipt that names another repository means an issue exists somewhere unexpected: the attempt is
    /// uncertain, never opened.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ReceiptForAnotherRepository_IsRetainedAsUncertain()
    {
        var probe = new IssueProviderProbe
        {
            Answer = repository => new IssueReferenceDto(repository with { NativeRepositoryId = "999" }, 55, "1", new Uri("https://github.com/other/repository/issues/55"))
        };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);

        FindingIssueReceipt receipt = await OpenAsync(scenario, Command(id));

        Assert.Equal(FindingIssueStatus.Uncertain, receipt.Status);
        Assert.Null(receipt.Issue);
    }

    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_CallerCancelsBeforeDispatch_ReleasesClaimForRetry()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        probe.BeforeDispatch = caller.Cancel;
        OpenFindingIssue command = Command(id);

        FindingIssueReceipt rejected = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueReceipt>((service, _) =>
            service.OpenAsync(command, caller.Token));

        Assert.Equal(FindingIssueStatus.Rejected, rejected.Status);
        Assert.Empty(probe.Created);
        Assert.Equal(rejected, Assert.Single((await scenario.FindingAsync(id))!.Issues));
        probe.BeforeDispatch = null;
        FindingIssueReceipt opened = await OpenAsync(scenario, command);
        Assert.Equal(FindingIssueStatus.Opened, opened.Status);
        Assert.Single(probe.Created);
    }

    /// <summary>
    /// An issue the provider acknowledged is retained although the caller cancelled right after the dispatch.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_CallerCancelsAfterDispatch_StillRetainsTheOpenedIssue()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        probe.AfterDispatch = caller.Cancel;
        OpenFindingIssue command = Command(id);

        FindingIssueReceipt opened = await scenario.ExecuteAsync<IFindingIssueService, FindingIssueReceipt>((service, _) => service.OpenAsync(command, caller.Token));

        Assert.True(caller.IsCancellationRequested);
        Assert.Equal(FindingIssueStatus.Opened, opened.Status);
        Assert.Equal(opened, Assert.Single((await scenario.FindingAsync(id))!.Issues));
        Assert.Single(probe.Created);
    }

    /// <summary>
    /// The target read answers only inside the workspace and only for a repository with one resolved identity.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task GetTargetAsync_ForeignWorkspaceOrUnresolvedRepository_ReadsNothingFromTheProvider(bool foreignWorkspace)
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        if (!foreignWorkspace)
        {
            scenario.Catalog.HostedRepositories = [];
        }

        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => scenario.ExecuteAsync<IFindingIssueService, FindingIssueTarget>((service, token) =>
            service.GetTargetAsync(foreignWorkspace ? ReviewsScenario.ForeignWorkspace : ReviewsScenario.Workspace, id, token)));

        Assert.IsType(foreignWorkspace ? typeof(ReviewNotFoundException) : typeof(ReviewValidationException), error);
        Assert.Equal(0, probe.TargetReads);
    }

    /// <summary>
    /// A second key must be refused while the first provider call is still in flight.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_OverlappingKeys_DispatchOnlyOnce()
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new IssueProviderProbe { AfterDispatch = () => reached.TrySetResult(), WaitForResponse = release.Task };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        Task<FindingIssueReceipt> first = OpenAsync(scenario, Command(id));
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, Command(id)));
            Assert.Single(probe.Created);
        }
        finally
        {
            release.TrySetResult();
            await first;
        }

        Assert.Equal(FindingIssueStatus.Opened, (await first).Status);
    }

    /// <summary>
    /// A failed local receipt update after dispatch leaves the original claim available for reconciliation.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ISSUES")]
    public async Task OpenAsync_ReceiptSaveFailsAfterDispatch_PreservesUncertainty()
    {
        var probe = new IssueProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario);
        OpenFindingIssue command = Command(id);
        await using (Epic.Reviews.Data.Sql.ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER fail_issue_receipt BEFORE UPDATE ON FindingIssuePublications
                BEGIN SELECT RAISE(ABORT, 'receipt write refused'); END;
                """, scenario.Token);
        }

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => OpenAsync(scenario, command));
        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        FindingIssueReceipt retainedReceipt = await OpenAsync(scenario, command);
        Assert.Equal(FindingIssueStatus.Uncertain, retainedReceipt.Status);
        Assert.Equal(new Uri("https://github.com/organization/repository"), retainedReceipt.RepositoryUrl);
        await Assert.ThrowsAsync<ReviewConflictException>(() => OpenAsync(scenario, Command(id)));
        Assert.Single(probe.Created);
    }

    private static OpenFindingIssue Command(string findingId) =>
        new(ReviewsScenario.Workspace, findingId, "issue-revision", Guid.NewGuid(), "Queue drops a request", "Text", RepositoryVisibility.Internal);

    private static Task<FindingIssueReceipt> OpenAsync(ReviewsScenario scenario, OpenFindingIssue command) =>
        scenario.ExecuteAsync<IFindingIssueService, FindingIssueReceipt>((service, token) => service.OpenAsync(command, token));

    private static async Task<ReviewsScenario> CreateAsync(IssueProviderProbe probe, Func<string, CancellationToken, Task>? arrangeDatabase = null)
    {
        ReviewsScenario scenario = await ReviewsScenario.CreateAsync((services, _) =>
        {
            services.AddSingleton<IRepositoryIssueService>(probe);
            services.AddSingleton<IGitOriginQueryService>(probe);
        }, arrangeDatabase: arrangeDatabase);
        scenario.Catalog.HostedRepositories = [new HostedRepository(Guid.NewGuid(), "organization/repository", s_identity)];
        return scenario;
    }

    private static async Task SetCurrentRevisionAsync(ReviewsScenario scenario, string findingId, string revisionId)
    {
        await using Epic.Reviews.Data.Sql.ReviewsDbContext db = scenario.OpenContext();
        Assert.Equal(1, await db.Database.ExecuteSqlAsync(
            $"UPDATE Findings SET CurrentRevisionId = {revisionId}, Version = Version + 1 WHERE FindingId = {findingId}", scenario.Token));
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
        internal Exception? Failure { get; set; }
        internal Func<ProviderRepositoryDto, IssueReferenceDto>? Answer { get; set; }
        internal Task WaitForResponse { get; init; } = Task.CompletedTask;
        internal Action? BeforeDispatch { get; set; }
        internal Action? AfterDispatch { get; set; }

        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) => Task.FromResult("origin:github");

        public Task<IssueTargetDto> ResolveTargetAsync(string origin, CancellationToken cancellationToken) =>
            GetTargetAsync(origin, s_identity, cancellationToken);

        public Task<IssueTargetDto> GetTargetAsync(string origin, ProviderRepositoryDto repository, CancellationToken cancellationToken)
        {
            TargetReads++;
            return Task.FromResult(new IssueTargetDto(repository, RepositoryVisibility.Internal, true, new Uri("https://github.com/organization/repository")));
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
