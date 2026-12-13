using Epic.Index;
using Epic.Index.Domain;
using Epic.Infra.Hosted.Http;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, what a redirect becomes for an Index operation. Local Epic follows none. A write
/// that is answered with one may have been carried out, so its outcome is unknown, and a read is unavailable.
/// </summary>
public sealed class RemoteIndexRedirectTests
{
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000b1");
    private static readonly Guid s_folder = new("40000000-0000-0000-0000-0000000000b2");
    private static readonly Guid s_upload = new("40000000-0000-0000-0000-0000000000b3");

    /// <summary>
    /// With 303 a host says where the result of a write is, so it may have stored the entry before it answered. After
    /// any other redirect local Epic cannot tell either. The person is not told that nothing was stored.
    /// </summary>
    /// <param name="status">The status of the redirect.</param>
    /// <param name="cancellationToken">Cancels the write when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments(303)]
    [Arguments(301)]
    [Arguments(302)]
    [Arguments(307)]
    [Arguments(308)]
    public async Task CreateFolderAsync_HostAnswersThePostWithARedirect_LeavesTheOutcomeUnknownAndFollowsNothing(int status,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = Redirecting(status);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources", cancellationToken);

        // Assert
        IndexCommitUnknownException failure = (await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>())!;
        await Assert.That((failure.InnerException as HostUnavailableException)?.Reason).IsEqualTo(HostUnavailableReason.Redirected);
        await Assert.That(host.Requests.Select(request => (request.Method, request.Address.Host))).IsEquivalentTo([("POST", "epic.test")]);
    }

    /// <summary>
    /// An upload is sent with PUT. A redirect leaves its outcome unknown as well, so the person repeats it with the
    /// same upload ID to settle it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the upload when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task UploadAsync_HostAnswersThePutWithARedirect_LeavesTheOutcomeUnknownAndFollowsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = Redirecting(303);
        await using var index = new ConnectedIndex(host);
        var upload = new UploadCommand(s_upload, new(s_workspace, "research"), s_folder, "evidence.md", null, "Evidence", null, "# Evidence");

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(upload, cancellationToken);

        // Assert
        IndexCommitUnknownException failure = (await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>())!;
        await Assert.That((failure.InnerException as HostUnavailableException)?.Reason).IsEqualTo(HostUnavailableReason.Redirected);
        await Assert.That(host.Requests.Select(request => (request.Method, request.Address.Host))).IsEquivalentTo([("PUT", "epic.test")]);
    }

    /// <summary>
    /// A read stores nothing, so a redirect leaves no outcome open: the read is unavailable.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task SourcesAsync_HostAnswersTheGetWithARedirect_IsUnavailableAndFollowsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = Redirecting(303);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That((failure.InnerException as HostUnavailableException)?.Reason).IsEqualTo(HostUnavailableReason.Redirected);
        await Assert.That(host.Requests.Select(request => (request.Method, request.Address.Host))).IsEquivalentTo([("GET", "epic.test")]);
    }

    private static ScriptedHost Redirecting(int status) => new ScriptedHost().Answer((_, _) =>
    {
        HttpResponseMessage response = ScriptedHost.Response(status, null, "application/json");
        response.Headers.Location = new("https://other.test/api/index/elsewhere");
        return Task.FromResult(response);
    });
}
