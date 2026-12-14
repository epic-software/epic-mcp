using Epic.Infra.Git;
using Epic.Workspace;
using Epic.Workspace.Domain;

namespace Epic.ContractTests;

/// <summary>
/// Exercises worktree stats and registrations with real local Git repositories and no provider connection.
/// </summary>
[Property("Requirement", "git-worktree-overview")]
public sealed class GitWorktreeReaderTests
{
    /// <summary>
    /// Both readers prefer the remote default branch and fall back consistently when its symbolic ref disappears.
    /// </summary>
    [Test]
    public async Task Comparison_OriginHeadDiffersFromMain_BothReadersUseTheDefaultAndThenFallback(CancellationToken cancellationToken)
    {
        using var checkout = new GitCheckoutFixture();
        await checkout.CommitAsync("tracked.txt", "original\n", cancellationToken);
        await checkout.GitAsync(["config", "core.autocrlf", "false"], cancellationToken);
        string initial = await checkout.GitAsync(["rev-parse", "HEAD"], cancellationToken);
        await checkout.CommitAsync("tracked.txt", "original\ncommitted\n", cancellationToken);
        string head = await checkout.GitAsync(["rev-parse", "HEAD"], cancellationToken);
        await checkout.GitAsync(["update-ref", "refs/remotes/origin/release", initial], cancellationToken);
        await checkout.GitAsync(["update-ref", "refs/remotes/origin/main", head], cancellationToken);
        await checkout.GitAsync(["symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/release"], cancellationToken);
        await File.AppendAllTextAsync(Path.Join(checkout.Path, "tracked.txt"), "working\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Join(checkout.Path, "untracked.txt"), "new\n", cancellationToken);
        var worktrees = new GitWorktreeReader();
        var changes = new GitRepositoryDiffReader();

        RepositoryWorktreeList overview = await worktrees.ListAsync(checkout.Path, cancellationToken);
        RepositoryChangeList diff = await changes.ListAsync(checkout.Path, "againstMain", null, cancellationToken);

        await Assert.That(overview.BaseRef).IsEqualTo("origin/release");
        await Assert.That(diff.BaseRef).IsEqualTo(overview.BaseRef);
        await Assert.That(diff.BaseCommit).IsEqualTo(initial);
        await Assert.That((await Assert.That(diff.Files).HasSingleItem()).Path).IsEqualTo("tracked.txt");
        RepositoryWorktreeStatistics main = await Assert.That(overview.Worktrees).HasSingleItem();
        await Assert.That(main.StatsError).IsNull();
        await Assert.That(main.ChangedFiles).IsEqualTo(1);
        await Assert.That(main.AddedLines).IsEqualTo(2);
        await Assert.That(main.DeletedLines).IsEqualTo(0);
        await Assert.That(main.CommitsAhead).IsEqualTo(1);
        await Assert.That(main.Uncommitted).IsEqualTo(2);
        await Assert.That(main.Author).IsEqualTo("Fixture");
        await Assert.That(main.LastCommit).IsNotNull();

        await checkout.GitAsync(["symbolic-ref", "--delete", "refs/remotes/origin/HEAD"], cancellationToken);
        overview = await worktrees.ListAsync(checkout.Path, cancellationToken);
        diff = await changes.ListAsync(checkout.Path, "againstMain", null, cancellationToken);
        await Assert.That(overview.BaseRef).IsEqualTo("origin/main");
        await Assert.That(diff.BaseRef).IsEqualTo(overview.BaseRef);
        await Assert.That(diff.Files).IsEmpty();
        main = await Assert.That(overview.Worktrees).HasSingleItem();
        await Assert.That(main.AddedLines).IsEqualTo(1);
        await Assert.That(main.CommitsAhead).IsEqualTo(0);
    }

    /// <summary>
    /// An unreadable index does not suppress the main checkout, detached rows or missing registrations.
    /// </summary>
    [Test]
    public async Task List_MissingBrokenAndDetachedWorktrees_RetainsTheOtherRows(CancellationToken cancellationToken)
    {
        using var checkout = new GitCheckoutFixture();
        await checkout.CommitAsync("tracked.txt", "original\n", cancellationToken);
        string root = Path.GetDirectoryName(checkout.Path)!;
        string detached = Path.Join(root, "detached");
        string broken = Path.Join(root, "broken");
        string missing = Path.Join(root, "missing");
        await checkout.GitAsync(["worktree", "add", "--detach", detached], cancellationToken);
        await checkout.GitAsync(["worktree", "add", "-b", "feature/broken", broken], cancellationToken);
        await checkout.GitAsync(["worktree", "add", "--detach", missing], cancellationToken);
        Directory.Delete(missing, recursive: true);
        await File.WriteAllBytesAsync(Path.Join(checkout.Path, ".git", "worktrees", "broken", "index"), [1, 2, 3], cancellationToken);
        var layout = WorkspaceLayout.Create(Path.Join(root, "workspace"));
        var subject = new GitWorktreeReader();

        RepositoryWorktreeList actual = await subject.ListAsync(checkout.Path, cancellationToken);
        RepositoryWorktreeLocation[] locations = await subject.LocationsAsync(checkout.Path, cancellationToken);

        await Assert.That(actual.Worktrees.Length).IsEqualTo(4);
        await Assert.That(WorkspacePath.Comparer.Equals(actual.Worktrees[0].Location.Path, checkout.Path)).IsTrue();
        await Assert.That(actual.Worktrees[0].StatsError).IsNull();
        RepositoryWorktreeStatistics detachedRow = Row(actual, detached);
        await Assert.That(detachedRow.Location.Branch).IsNull();
        await Assert.That(detachedRow.Location.Missing).IsFalse();
        await Assert.That(detachedRow.StatsError).IsNull();
        await Assert.That(new WorkspaceCheckoutFiles().IsManagedWorktree(layout, "checkout", detachedRow.Location.Path)).IsFalse();
        await Assert.That(Row(actual, broken).Location.Branch).IsEqualTo("feature/broken");
        await Assert.That(Row(actual, broken).StatsError).IsNotNull();
        await Assert.That(Row(actual, missing).Location.Missing).IsTrue();
        await Assert.That(Row(actual, missing).ChangedFiles).IsNull();
        await Assert.That(locations.Select(location => location.Id)).IsEquivalentTo(
            actual.Worktrees.Select(row => row.Location.Id), CollectionOrdering.Matching);
    }

    [Test]
    public async Task Read_WorktreeDirectoryReplaced_RefusesTheStaleRegistration(CancellationToken cancellationToken)
    {
        using var checkout = new GitCheckoutFixture();
        await checkout.CommitAsync("tracked.txt", "original\n", cancellationToken);
        string root = Path.GetDirectoryName(checkout.Path)!;
        string linked = Path.Join(root, "linked");
        await checkout.GitAsync(["worktree", "add", "--detach", linked], cancellationToken);
        var worktrees = new GitWorktreeReader();
        var diff = new GitRepositoryDiffReader();
        string id = (await worktrees.LocationsAsync(checkout.Path, cancellationToken)).Single(location => location.Path == linked).Id;
        await File.AppendAllTextAsync(Path.Join(linked, "tracked.txt"), "linked edit\n", cancellationToken);
        RepositoryChangeList changes = await diff.ListAsync(checkout.Path, "workingTree", null, cancellationToken, id);
        RepositoryChangedFile change = await Assert.That(changes.Files).HasSingleItem();
        await Assert.That(change.Path).IsEqualTo("tracked.txt");

        Directory.Move(linked, Path.Join(root, "moved"));
        Directory.CreateDirectory(linked);
        await checkout.GitAsync(["-C", linked, "init", "--quiet"], cancellationToken);

        await Assert.That(() => diff.ListAsync(checkout.Path, "workingTree", null, cancellationToken, id))
            .ThrowsExactly<RepositoryChangesException>();
        await Assert.That(() => diff.CommitsAsync(checkout.Path, null, cancellationToken, id))
            .ThrowsExactly<RepositoryChangesException>();
        await Assert.That(() => diff.PatchAsync(checkout.Path, changes, change, cancellationToken, id))
            .ThrowsExactly<RepositoryChangesException>();
        RepositoryWorktreeStatistics selected = Row(await worktrees.ListAsync(checkout.Path, cancellationToken), linked);
        await Assert.That(selected.Location.Missing).IsTrue();
        await Assert.That(selected.Uncommitted).IsNull();
    }

    /// <summary>
    /// Overview bounds the table while opaque identities can still be resolved against all registrations.
    /// </summary>
    [Test]
    public async Task List_MoreThanFiftyRegistrations_CapsTheOverview(CancellationToken cancellationToken)
    {
        using var checkout = new GitCheckoutFixture();
        await checkout.CommitAsync("tracked.txt", "original\n", cancellationToken);
        string root = Path.GetDirectoryName(checkout.Path)!;
        for (var index = 0; index < 50; index++)
        {
            string path = Path.Join(root, $"tree-{index}");
            await checkout.GitAsync(["worktree", "add", "--detach", "--quiet", path], cancellationToken);
            Directory.Delete(path, recursive: true);
        }

        var subject = new GitWorktreeReader();
        RepositoryWorktreeList overview = await subject.ListAsync(checkout.Path, cancellationToken);

        await Assert.That(overview.Truncated).IsTrue();
        await Assert.That(overview.Worktrees.Length).IsEqualTo(50);
        await Assert.That((await subject.LocationsAsync(checkout.Path, cancellationToken)).Length).IsEqualTo(51);
    }

    /// <summary>
    /// Deletion checks see dirty files, stashed changes and an unpushed commit reachable only from a detached checkout.
    /// </summary>
    [Test]
    public async Task InspectDeletion_DetachedCommitAndLocalChanges_ReportsEachKind(CancellationToken cancellationToken)
    {
        using var checkout = new GitCheckoutFixture();
        await checkout.CommitAsync("tracked.txt", "original\n", cancellationToken);
        string upstream = await checkout.GitAsync(["rev-parse", "HEAD"], cancellationToken);
        await checkout.GitAsync(["update-ref", "refs/remotes/origin/main", upstream], cancellationToken);
        await checkout.CommitAsync("tracked.txt", "local commit\n", cancellationToken);
        string detached = Path.Join(Path.GetDirectoryName(checkout.Path), "detached");
        await checkout.GitAsync(["worktree", "add", "--detach", detached], cancellationToken);
        await checkout.GitAsync(["reset", "--hard", upstream], cancellationToken);
        await File.AppendAllTextAsync(Path.Join(checkout.Path, "tracked.txt"), "saved in stash\n", cancellationToken);
        await checkout.GitAsync(["-c", "user.name=Fixture", "-c", "user.email=fixture@example.com", "stash", "push", "--quiet"], cancellationToken);
        await File.WriteAllTextAsync(Path.Join(detached, "untracked.txt"), "uncommitted\n", cancellationToken);

        var reader = new GitWorktreeReader();
        RepositoryWorktreeLocation[] locations = await reader.LocationsAsync(checkout.Path, cancellationToken);
        CheckoutDeletionInspection repository = await reader.InspectDeletionAsync(checkout.Path, locations, true, cancellationToken);
        await Assert.That(repository.LocalWork).IsEquivalentTo(
            ["Detached checkout: 1 file(s) with uncommitted changes", "1 commit(s) absent from remote-tracking branches", "1 stash(es)"]);
        await Assert.That(repository.OutsideWorktrees).IsEmpty();

        RepositoryWorktreeLocation linked = locations.Single(location => location.Branch is null);
        CheckoutDeletionInspection orphan = await reader.InspectDeletionAsync(checkout.Path, [linked], false, cancellationToken);
        await Assert.That(orphan.LocalWork).Contains("The detached worktree has commits without a surviving branch or tag.");
        string detachedHead = await checkout.GitAsync(["-C", detached, "rev-parse", "HEAD"], cancellationToken);
        await checkout.GitAsync(["branch", "keep-local", detachedHead], cancellationToken);
        CheckoutDeletionInspection retained = await reader.InspectDeletionAsync(checkout.Path, [linked], false, cancellationToken);
        await Assert.That(retained.LocalWork).DoesNotContain("The detached worktree has commits without a surviving branch or tag.");
    }

    [Test]
    public async Task InspectDeletion_OnlyLocalNotes_RequiresApproval(CancellationToken cancellationToken)
    {
        using var checkout = new GitCheckoutFixture();
        await checkout.CommitAsync("tracked.txt", "content\n", cancellationToken);
        string head = await checkout.GitAsync(["rev-parse", "HEAD"], cancellationToken);
        await checkout.GitAsync(["update-ref", "refs/remotes/origin/main", head], cancellationToken);
        await checkout.GitAsync(["-c", "user.name=Fixture", "-c", "user.email=fixture@example.com", "notes", "add", "-m", "keep this"], cancellationToken);
        var reader = new GitWorktreeReader();
        RepositoryWorktreeLocation[] locations = await reader.LocationsAsync(checkout.Path, cancellationToken);

        CheckoutDeletionInspection plan = await reader.InspectDeletionAsync(checkout.Path, locations, true, cancellationToken);

        await Assert.That(plan.LocalWork).Contains("Repository: 1 local Git ref(s) outside branches, tags and remotes");
    }

    [Test]
    public async Task InspectDeletion_CleanSubmoduleWithUnpublishedBranch_RequiresApproval(CancellationToken cancellationToken)
    {
        using var source = new GitCheckoutFixture();
        await source.CommitAsync("library.txt", "published\n", cancellationToken);
        string published = await source.GitAsync(["rev-parse", "HEAD"], cancellationToken);
        using var parent = new GitCheckoutFixture();
        await parent.CommitAsync("readme.txt", "parent\n", cancellationToken);
        await parent.GitAsync(["-c", "protocol.file.allow=always", "submodule", "add", "--", source.Path, "modules/library"], cancellationToken);
        await parent.GitAsync(["-c", "user.name=Fixture", "-c", "user.email=fixture@example.com", "commit", "-m", "Add library"], cancellationToken);
        string module = Path.Join(parent.Path, "modules", "library");
        await parent.GitAsync(["-C", module, "switch", "-c", "retained-local"], cancellationToken);
        await parent.GitAsync(["-C", module, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.com",
            "commit", "--allow-empty", "-m", "Local branch commit"], cancellationToken);
        await parent.GitAsync(["-C", module, "switch", "--detach", published], cancellationToken);
        var reader = new GitWorktreeReader();
        RepositoryWorktreeLocation[] locations = await reader.LocationsAsync(parent.Path, cancellationToken);

        CheckoutDeletionInspection plan = await reader.InspectDeletionAsync(parent.Path, locations, true, cancellationToken);

        await Assert.That(plan.LocalWork).Contains("Submodule modules/library: local commits or stashes");
    }

    /// <summary>
    /// The version gate rejects older or unreadable versions and admits Git for Windows at the minimum.
    /// </summary>
    [Test]
    [Arguments("git version 2.40.2", false)]
    [Arguments("git version 2.41.0.windows.1", true)]
    [Arguments("git version 2.50.0", true)]
    [Arguments("unexpected response", false)]
    public async Task Worktrees_InstalledGitVersion_RequiresTheMinimum(string version, bool supported)
    {
        await Assert.That(GitWorktreeReader.SupportsWorktrees(version)).IsEqualTo(supported);
    }

    private static RepositoryWorktreeStatistics Row(RepositoryWorktreeList list, string path) =>
        list.Worktrees.Single(row => WorkspacePath.Comparer.Equals(row.Location.Path, path));
}
