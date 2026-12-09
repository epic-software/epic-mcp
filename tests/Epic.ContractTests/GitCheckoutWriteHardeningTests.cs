using System.Diagnostics;
using Epic.Infra.Git;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.ContractTests;

/// <summary>
/// Exercises checkout writes and quarantine against local repositories, temporary directories and marker hooks.
/// </summary>
[Property("Requirement", "git-checkout-hardening")]
[NotInParallel]
public sealed class GitCheckoutWriteHardeningTests
{
    /// <summary>
    /// A clone uses no template hook and publishes only a completed checkout.
    /// </summary>
    [Test]
    public async Task Clone_TemplateHookAndMissingRemote_PublishesOnlyTheSuccessfulClone(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        Uri bare = await BareAsync(fixture, cancellationToken);
        string template = Path.Join(Path.GetDirectoryName(fixture.Path), "git-template");
        InstallHook(fixture, Path.Join(template, "hooks"));
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles());
        string? inherited = Environment.GetEnvironmentVariable("GIT_TEMPLATE_DIR");
        try
        {
            Environment.SetEnvironmentVariable("GIT_TEMPLATE_DIR", template);
            await writer.CloneAsync(layout, "pricing", bare, Guid.NewGuid(), cancellationToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_TEMPLATE_DIR", inherited);
        }

        string clone = layout.MainCheckoutPath("pricing");
        await Assert.That(File.Exists(Path.Join(clone, "tracked.txt"))).IsTrue();
        await Assert.That(File.Exists(fixture.Marker)).IsFalse();

        var absent = new Uri(Path.Join(Path.GetDirectoryName(fixture.Path), "missing.git"));
        WorkspaceWorktreeException error = (await Assert.That(() => writer.CloneAsync(layout, "missing", absent, Guid.NewGuid(), cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).DoesNotContain(absent.LocalPath, StringComparison.OrdinalIgnoreCase);
        await Assert.That(Directory.Exists(layout.MainCheckoutPath("missing"))).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(layout.ReposPath())).IsEquivalentTo([clone]);
    }

    /// <summary>
    /// Worktree commands ignore a checkout hook, reject branches in use and preserve changes until approved.
    /// </summary>
    [Test]
    public async Task Worktree_HookAndDirtyFiles_RemovesOnlyAfterDiscardIsApproved(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles());
        string clone = layout.MainCheckoutPath("pricing");
        await writer.CloneAsync(layout, "pricing", await BareAsync(fixture, cancellationToken), Guid.NewGuid(), cancellationToken);
        string hooks = Path.Join(Path.GetDirectoryName(fixture.Path), "hooks");
        InstallHook(fixture, hooks);
        await fixture.GitAsync(["-C", clone, "config", "core.hooksPath", hooks], cancellationToken);

        string worktree = await writer.AddBranchAsync(layout, "pricing", "feature/pricing", "HEAD", cancellationToken);

        await Assert.That(worktree).IsEqualTo(layout.WorktreePath("pricing", "feature-pricing"));
        await Assert.That(File.Exists(fixture.Marker)).IsFalse();
        WorkspaceWorktreeException inUse = (await Assert.That(
            () => writer.AddBranchAsync(layout, "pricing", "feature/pricing", null, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(inUse.Message).Contains("already checked out", StringComparison.Ordinal);

        await File.AppendAllTextAsync(Path.Join(worktree, "tracked.txt"), "unsaved\n", cancellationToken);
        await Assert.That(await writer.RemoveAsync(layout, "pricing", worktree, false, cancellationToken)).IsFalse();
        await Assert.That(Directory.Exists(worktree)).IsTrue();
        await Assert.That(await writer.RemoveAsync(layout, "pricing", worktree, true, cancellationToken)).IsTrue();
        await Assert.That(Directory.Exists(worktree)).IsFalse();
        await Assert.That(File.Exists(Path.Join(clone, "tracked.txt"))).IsTrue();
    }

    /// <summary>
    /// Changes to an existing metadata file or to the file list invalidate the staged snapshot.
    /// </summary>
    [Test]
    public async Task MissingWorktree_ChangedStagedSnapshot_RestoresAndRecoversBothJournalPhases(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        var files = new WorkspaceCheckoutFiles();
        var writer = new GitCheckoutWriter(files);
        string clone = layout.MainCheckoutPath("pricing");
        await fixture.CommitAsync("earlier.txt", "earlier\r\n", cancellationToken);
        await writer.CloneAsync(layout, "pricing", await BareAsync(fixture, cancellationToken), Guid.NewGuid(), cancellationToken);
        string previous = await fixture.GitAsync(["-C", clone, "rev-parse", "HEAD^"], cancellationToken);
        string outside = Path.Join(Path.GetDirectoryName(fixture.Path), "outside");
        await fixture.GitAsync(["-C", clone, "worktree", "add", "--detach", outside], cancellationToken);
        string admin = await fixture.GitAsync(["-C", outside, "rev-parse", "--absolute-git-dir"], cancellationToken);
        File.Delete(Path.Join(outside, ".git"));

        using IDisposable gate = files.AcquireMutation(layout, "pricing");
        var reader = new GitWorktreeReader();
        RepositoryWorktreeLocation location = (await reader.LocationsAsync(clone, cancellationToken)).Single(item => item.CanForget);
        CheckoutDeletionInspection preview = await writer.InspectMissingAsync(layout, "pricing", location, cancellationToken);
        string head = Path.Join(admin, "HEAD");
        // Both tips have a surviving branch. The approval must change because of the HEAD file alone.
        await File.WriteAllTextAsync(head, previous + "\r\n", cancellationToken);
        CheckoutDeletionInspection updated = await writer.InspectMissingAsync(layout, "pricing", location, cancellationToken);
        await Assert.That(updated.LocalWork).IsEquivalentTo(preview.LocalWork);
        await Assert.That(updated.Fingerprint).IsNotEqualTo(preview.Fingerprint);
        await Assert.That(await writer.ForgetMissingAsync(layout, "pricing", location, preview.Fingerprint, cancellationToken))
            .IsEqualTo(MissingWorktreeRemovalStatus.Changed);
        await Assert.That((await File.ReadAllTextAsync(head, cancellationToken)).Trim()).IsEqualTo(previous);

        await File.WriteAllTextAsync(Path.Join(admin, "MERGE_MSG"), "New metadata\r\n", cancellationToken);
        MissingWorktreeRemovalStatus changed = await writer.ForgetMissingAsync(layout, "pricing", location, updated.Fingerprint, cancellationToken);
        await Assert.That(changed).IsEqualTo(MissingWorktreeRemovalStatus.Changed);
        await Assert.That(File.Exists(Path.Join(admin, "MERGE_MSG"))).IsTrue();

        var journal = new GitWorktreeRemovalJournal(clone);
        _ = journal.Stage(admin);
        await Assert.That(Directory.Exists(admin)).IsFalse();
        files.RecoverWorktreeRemoval(layout, "pricing");
        await Assert.That(File.Exists(Path.Join(admin, "MERGE_MSG"))).IsTrue();
        await Assert.That(files.WorktreeRemovalJournalPath(layout, "pricing")).IsNull();

        string staged = journal.Stage(admin);
        journal.Commit(staged);
        files.RecoverWorktreeRemoval(layout, "pricing");
        await Assert.That(Directory.Exists(admin)).IsFalse();
        await Assert.That(files.WorktreeRemovalJournalPath(layout, "pricing")).IsNull();
        await Assert.That(File.Exists(Path.Join(outside, "tracked.txt"))).IsTrue();
    }

    /// <summary>
    /// A linked destination and an external worktree cannot redirect writes outside the workspace layout.
    /// </summary>
    [Test]
    public async Task Worktree_LinkedTargetAndExternalCheckout_AreRefused(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles());
        string clone = layout.MainCheckoutPath("pricing");
        await writer.CloneAsync(layout, "pricing", await BareAsync(fixture, cancellationToken), Guid.NewGuid(), cancellationToken);
        string outside = Path.Join(Path.GetDirectoryName(fixture.Path), "outside");
        await fixture.GitAsync(["-C", clone, "worktree", "add", "--detach", outside], cancellationToken);
        string parentAlias = Path.Join(layout.WorktreesPath(), "pricing");
        await LinkDirectoryAsync(parentAlias, outside, cancellationToken);
        try
        {
            await Assert.That(() => writer.AddBranchAsync(layout, "pricing", "feature/pricing", "HEAD", cancellationToken))
                .ThrowsExactly<WorkspaceWorktreeException>();
            await Assert.That(() => writer.RemoveAsync(layout, "pricing", outside, true, cancellationToken))
                .ThrowsExactly<WorkspaceWorktreeException>();
            await Assert.That(() => writer.RemoveAsync(layout, "pricing", clone, true, cancellationToken))
                .ThrowsExactly<WorkspaceWorktreeException>();
            await Assert.That(Directory.Exists(Path.Join(outside, "feature-pricing"))).IsFalse();
            await Assert.That(File.Exists(Path.Join(outside, "tracked.txt"))).IsTrue();
        }
        finally
        {
            Directory.Delete(parentAlias);
        }
    }

    /// <summary>
    /// A failed catalog write can restore quarantined folders, and final removal keeps an external worktree and link target.
    /// </summary>
    [Test]
    public async Task Quarantine_ReadOnlyFilesAndLinkedDirectory_RemovesOnlyWorkspaceData(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        var files = new WorkspaceCheckoutFiles();
        var writer = new GitCheckoutWriter(files);
        string clone = layout.MainCheckoutPath("pricing");
        await writer.CloneAsync(layout, "pricing", await BareAsync(fixture, cancellationToken), Guid.NewGuid(), cancellationToken);
        string managed = await writer.AddBranchAsync(layout, "pricing", "feature/pricing", "HEAD", cancellationToken);
        string outside = Path.Join(Path.GetDirectoryName(fixture.Path), "outside");
        await fixture.GitAsync(["-C", clone, "worktree", "add", "--detach", outside], cancellationToken);
        string link = Path.Join(clone, "junction");
        await LinkDirectoryAsync(link, outside, cancellationToken);

        try
        {
            string readOnly = Path.Join(clone, ".git", "read-only-object");
            await File.WriteAllTextAsync(readOnly, "fixture\r\n", cancellationToken);
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);
            string sibling = layout.WorktreePath("pricing", "manual");
            Directory.CreateDirectory(sibling);
            CheckoutDirectoryMove[]? journal = null;
            Task<bool> Record(CheckoutDirectoryMove[] moves)
            {
                journal = moves;
                return Task.FromResult(true);
            }

            _ = await files.QuarantineAsync(layout, "pricing", [managed], Record);
            await Assert.That(Directory.Exists(clone)).IsFalse();
            await Assert.That(Directory.Exists(managed)).IsFalse();
            await Assert.That(journal).IsNotNull();
            var intent = new CheckoutDeletionIntent(Guid.NewGuid(), Guid.NewGuid(), "pricing", layout.Folder, journal!);
            new WorkspaceCheckoutFiles().RecoverQuarantine(layout, intent);
            await Assert.That(File.Exists(readOnly)).IsTrue();
            await Assert.That(Directory.Exists(managed)).IsTrue();

            _ = await files.QuarantineAsync(layout, "pricing", [managed], Record);
            new WorkspaceCheckoutFiles().RecoverQuarantine(layout, intent with { Moves = journal!, Released = true });

            await Assert.That(Directory.EnumerateFileSystemEntries(layout.ReposPath())).IsEmpty();
            await Assert.That(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(managed)!)).IsEquivalentTo([sibling]);
            await Assert.That(File.Exists(Path.Join(outside, "tracked.txt"))).IsTrue();
        }
        finally
        {
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }
        }
    }

    /// <summary>
    /// A Windows handle that prevents deletion leaves the checkout in place before the catalog can change.
    /// </summary>
    [Test]
    public async Task Quarantine_WindowsFileInUse_LeavesTheCheckoutInPlace(CancellationToken cancellationToken)
    {
        Skip.Unless(OperatingSystem.IsWindows(), "Windows file sharing controls whether a child can be removed.");
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        var files = new WorkspaceCheckoutFiles();
        var writer = new GitCheckoutWriter(files);
        string clone = layout.MainCheckoutPath("pricing");
        await writer.CloneAsync(layout, "pricing", await BareAsync(fixture, cancellationToken), Guid.NewGuid(), cancellationToken);
        string tracked = Path.Join(clone, "tracked.txt");

        using (FileStream held = File.Open(tracked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.That(() => files.QuarantineAsync(layout, "pricing", [], _ => Task.FromResult(true))).ThrowsExactly<WorkspaceWorktreeException>();
        }

        await Assert.That(File.Exists(tracked)).IsTrue();
        await Assert.That(Directory.EnumerateFileSystemEntries(layout.ReposPath())).IsEquivalentTo([clone]);
    }

    /// <summary>
    /// A clone is made in the staging folder its operation names, and that folder is gone after success and after failure.
    /// </summary>
    [Test]
    public async Task Clone_OperationId_StagesInItsFolderAndRemovesItAfterSuccessAndFailure(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        Uri bare = await BareAsync(fixture, cancellationToken);
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles());
        var succeeded = Guid.NewGuid();
        var missing = Guid.NewGuid();
        var occupied = Guid.NewGuid();

        await writer.CloneAsync(layout, "pricing", bare, succeeded, cancellationToken);
        var absent = new Uri(Path.Join(Path.GetDirectoryName(fixture.Path), "missing.git"));
        await Assert.That(() => writer.CloneAsync(layout, "missing", absent, missing, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        // Git refuses to clone into a folder that is not empty, so this clone can only fail in the folder its operation names.
        string staged = layout.CloneStagingPath(occupied);
        Directory.CreateDirectory(staged);
        await File.WriteAllTextAsync(Path.Join(staged, "left-behind.txt"), "fixture\r\n", cancellationToken);
        await Assert.That(() => writer.CloneAsync(layout, "occupied", bare, occupied, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();

        string clone = layout.MainCheckoutPath("pricing");
        await Assert.That(File.Exists(Path.Join(clone, "tracked.txt"))).IsTrue();
        await Assert.That(Directory.Exists(layout.CloneStagingPath(succeeded))).IsFalse();
        await Assert.That(Directory.Exists(layout.CloneStagingPath(missing))).IsFalse();
        await Assert.That(Directory.Exists(staged)).IsFalse();
        await Assert.That(Directory.Exists(layout.MainCheckoutPath("occupied"))).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(layout.ReposPath())).IsEquivalentTo([clone]);
    }

    /// <summary>
    /// The staging folder of an abandoned clone goes with its read-only files, and its siblings stay.
    /// </summary>
    [Test]
    public async Task RemoveStagedClone_FolderWithReadOnlyFiles_RemovesOnlyThatFolder(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        var files = new WorkspaceCheckoutFiles();
        var abandoned = Guid.NewGuid();
        string staged = layout.CloneStagingPath(abandoned);
        string objects = Path.Join(staged, ".git", "objects");
        Directory.CreateDirectory(objects);
        string readOnly = Path.Join(objects, "read-only-object");
        await File.WriteAllTextAsync(readOnly, "fixture\r\n", cancellationToken);
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        string sibling = layout.CloneStagingPath(Guid.NewGuid());
        Directory.CreateDirectory(sibling);
        string checkout = layout.MainCheckoutPath("pricing");
        Directory.CreateDirectory(checkout);

        files.RemoveStagedClone(layout, abandoned);

        await Assert.That(Directory.Exists(staged)).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(layout.ReposPath())).IsEquivalentTo([checkout, sibling]);
    }

    /// <summary>
    /// A staging folder that is gone already leaves nothing to do.
    /// </summary>
    [Test]
    public async Task RemoveStagedClone_FolderMissing_DoesNothing()
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        var files = new WorkspaceCheckoutFiles();
        string checkout = layout.MainCheckoutPath("pricing");
        Directory.CreateDirectory(checkout);

        files.RemoveStagedClone(layout, Guid.NewGuid());

        await Assert.That(Directory.EnumerateFileSystemEntries(layout.ReposPath())).IsEquivalentTo([checkout]);
    }

    /// <summary>
    /// A link inside the staging folder goes without its target, and a staging folder that is itself a link stays.
    /// </summary>
    [Test]
    public async Task RemoveStagedClone_LinkedDirectories_RemovesNothingOutsideTheStagingFolder(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        var files = new WorkspaceCheckoutFiles();
        string outside = Path.Join(Path.GetDirectoryName(fixture.Path), "outside");
        Directory.CreateDirectory(outside);
        string kept = Path.Join(outside, "kept.txt");
        await File.WriteAllTextAsync(kept, "fixture\r\n", cancellationToken);
        var inner = Guid.NewGuid();
        string staged = layout.CloneStagingPath(inner);
        Directory.CreateDirectory(staged);
        await LinkDirectoryAsync(Path.Join(staged, "junction"), outside, cancellationToken);
        var linked = Guid.NewGuid();
        string redirected = layout.CloneStagingPath(linked);
        await LinkDirectoryAsync(redirected, outside, cancellationToken);

        try
        {
            files.RemoveStagedClone(layout, inner);
            files.RemoveStagedClone(layout, linked);

            await Assert.That(Directory.Exists(staged)).IsFalse();
            await Assert.That(Directory.Exists(redirected)).IsTrue();
            await Assert.That(File.Exists(kept)).IsTrue();
        }
        finally
        {
            if (Directory.Exists(redirected))
            {
                Directory.Delete(redirected);
            }
        }
    }

    /// <summary>
    /// Rejects linked ancestors during setup, before Epic creates or reports a ready layout.
    /// </summary>
    [Test]
    public async Task EnsureLayout_LinkAboveWorkspace_RefusesSetupAndReadiness(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        string parent = Path.GetDirectoryName(fixture.Path)!;
        string target = Directory.CreateDirectory(Path.Join(parent, "folder-target")).FullName;
        string alias = Path.Join(parent, "folder-alias");
        var layout = WorkspaceLayout.Create(Path.Join(alias, "lab"));
        var files = new WorkspaceFolderFiles();
        await LinkDirectoryAsync(alias, target, cancellationToken);
        try
        {
            WorkspaceSetupException refused = (await Assert.That(() => files.TryEnsureLayout(layout, [], CancellationToken.None))
                .ThrowsExactly<WorkspaceSetupException>())!;
            await Assert.That(refused.Message).Contains("filesystem links", StringComparison.Ordinal);
            await Assert.That(Directory.EnumerateFileSystemEntries(target)).IsEmpty();

            Directory.CreateDirectory(Path.Join(target, "lab", "repos"));
            Directory.CreateDirectory(Path.Join(target, "lab", "worktrees"));
            await Assert.That(files.HasLayout(layout)).IsFalse();
        }
        finally
        {
            Directory.Delete(alias);
        }
    }

    /// <summary>
    /// Detached review checkouts must use the exact fetched commit verified by the provider.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AddReview_FetchedHead_RequiresTheVerifiedCommit(bool moved, CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        Uri bare = await BareAsync(fixture, cancellationToken);
        string verified = await fixture.GitAsync(["rev-parse", "HEAD"], cancellationToken);
        WorkspaceReviewHead head = ReviewHead(verified);
        if (moved)
        {
            await fixture.CommitAsync("updated.txt", "New review commit\r\n", cancellationToken);
        }

        await fixture.GitAsync(["-C", bare.LocalPath, "fetch", "--quiet", "--", fixture.Path, $"refs/heads/main:{head.RefName}"], cancellationToken);
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles(), async (checkout, review, token) =>
            _ = await fixture.GitAsync(["-C", checkout.Path, "fetch", "--quiet", "--", bare.LocalPath, review.RefName], token));
        await writer.CloneAsync(layout, "pricing", bare, Guid.NewGuid(), cancellationToken);

        string path = layout.WorktreePath("pricing", "pr-42");
        if (moved)
        {
            WorkspaceWorktreeException refused = (await Assert.That(() => writer.AddReviewAsync(layout, "pricing", head, cancellationToken))
                .ThrowsExactly<WorkspaceWorktreeException>())!;
            await Assert.That(refused.Message).Contains("The pull request head changed.", StringComparison.Ordinal);
            await Assert.That(Directory.Exists(path)).IsFalse();
            return;
        }

        await Assert.That(await writer.AddReviewAsync(layout, "pricing", head, cancellationToken)).IsEqualTo(path);
        await Assert.That(await fixture.GitAsync(["-C", path, "rev-parse", "HEAD"], cancellationToken)).IsEqualTo(verified);
        await Assert.That(await fixture.GitAsync(["-C", path, "rev-parse", "--abbrev-ref", "HEAD"], cancellationToken)).IsEqualTo("HEAD");
    }

    /// <summary>
    /// Network fetches accept installation settings and refuse network overrides from the checkout.
    /// </summary>
    [Test]
    public async Task AddReview_LocalNetworkConfiguration_RefusesBeforeFetching(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        WorkspaceLayout layout = Layout(fixture);
        Uri bare = await BareAsync(fixture, cancellationToken);
        string verified = await fixture.GitAsync(["rev-parse", "HEAD"], cancellationToken);
        var writer = new GitCheckoutWriter(new WorkspaceCheckoutFiles(), (_, _, _) =>
            throw new InvalidOperationException("The network boundary must not be reached."));
        await writer.CloneAsync(layout, "pricing", bare, Guid.NewGuid(), cancellationToken);
        await fixture.GitAsync(["-C", layout.MainCheckoutPath("pricing"), "config", "--local", "http.version", "HTTP/1.1"], cancellationToken);

        WorkspaceWorktreeException refused = (await Assert.That(() => writer.AddReviewAsync(layout, "pricing", ReviewHead(verified), cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(refused.Message).Contains("Use installation Git settings", StringComparison.Ordinal);
        await Assert.That(Directory.Exists(layout.WorktreePath("pricing", "pr-42"))).IsFalse();
    }

    private static WorkspaceReviewHead ReviewHead(string commit)
    {
        if (!GitObjectId.TryParse(commit, out GitObjectId? verified))
        {
            throw new InvalidOperationException("The fixture did not produce a commit ID.");
        }

        var address = new Uri("https://example.invalid/reviews.git");
        return new(42, address.AbsoluteUri, address, "refs/pull/42/head", verified);
    }

    private static WorkspaceLayout Layout(GitCheckoutFixture fixture)
    {
        var layout = WorkspaceLayout.Create(Path.Join(Path.GetDirectoryName(fixture.Path), "workspace"));
        new WorkspaceFolderFiles().TryEnsureLayout(layout, [], CancellationToken.None);
        return layout;
    }

    private static async Task<Uri> BareAsync(GitCheckoutFixture fixture, CancellationToken cancellationToken)
    {
        await fixture.CommitAsync("tracked.txt", "original\n", cancellationToken);
        string bare = Path.Join(Path.GetDirectoryName(fixture.Path), "remote.git");
        await fixture.GitAsync(["clone", "--bare", "--quiet", "--", fixture.Path, bare], cancellationToken);
        return new Uri(bare);
    }

    private static void InstallHook(GitCheckoutFixture fixture, string folder)
    {
        Directory.CreateDirectory(folder);
        string hook = Path.Join(folder, "post-checkout");
        File.Copy(fixture.WriteMarkerProgram(), hook);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static async Task LinkDirectoryAsync(string path, string target, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(path, target);
            return;
        }

        // A junction is available on Windows even when the test account cannot create a symbolic link.
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.Environment["EPIC_FIXTURE_JUNCTION"] = path;
        start.Environment["EPIC_FIXTURE_JUNCTION_TARGET"] = target;
        foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-Command",
            "New-Item -ItemType Junction -Path $env:EPIC_FIXTURE_JUNCTION -Target $env:EPIC_FIXTURE_JUNCTION_TARGET -ErrorAction Stop | Out-Null" })
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> errors = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("The fixture junction could not be created: " + await errors);
        }
    }
}
