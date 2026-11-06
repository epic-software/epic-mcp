using Epic.Labs.Workspace;
using Epic.Labs.Workspace.Persistence;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class AdoPullRequestSourceTests
{
    [Fact]
    public async Task Origin_RejectsOrdinaryFoldersBeforeGitCanInheritAParentRepository()
    {
        using var directory = new TemporaryDirectory();
        var source = new AdoPullRequestSource(new UnusedSettings());
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ListAsync(directory.Path, CancellationToken.None));
        Assert.Contains("not a Git repository root", error.Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.ListAsync(directory.Path, new CancellationToken(true)));
    }

    [Fact]
    public async Task Origin_ReadsOnlyTheRegisteredGitRootWithoutConsumingHostInput()
    {
        using var directory = new TemporaryDirectory();
        var git = Path.Combine(directory.Path, ".git");
        Directory.CreateDirectory(Path.Combine(git, "objects"));
        Directory.CreateDirectory(Path.Combine(git, "refs"));
        await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/main\r\n");
        await File.WriteAllTextAsync(Path.Combine(git, "config"),
            "[core]\r\nrepositoryformatversion = 0\r\nbare = false\r\n[remote \"origin\"]\r\nurl = https://github.com/example/repository\r\n");
        var source = new AdoPullRequestSource(new UnusedSettings());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ListAsync(directory.Path, timeout.Token));
        Assert.Contains("Azure DevOps origin remote", error.Message);
    }

    private sealed class UnusedSettings : ISettingsStore
    {
        public Epic.Domain.Settings Read(CancellationToken cancellationToken) => throw new InvalidOperationException("Provider settings must not be read for unsupported origins.");
        public void Save(Epic.Domain.Settings settings, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }
}
