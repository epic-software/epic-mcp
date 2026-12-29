using System.Text.Json;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;
using Epic.Infra.Hosted.Http;
using Epic.Requests;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// How a PC reads the answers of a host to the Designer API, at the HTTP boundary: the receipt of a typed request, the
/// failures around it, a refusal of the signed-in person and the version of the contract.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedDesignerHostAnswerTests
{
    private const string Requirement = "designer-connected-storage";
    private const string RenewedToken = "access-token-two";
    private const string Unconfirmed = "The host did not confirm the request, so it may have been carried out. Make the same call again to settle it, with the same update ID for an assessment. Nothing is stored twice.";
    private const string Refused = "Access to the connected Designer was refused.";

    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;
    private static readonly Guid s_request = new("76000000-0000-0000-0000-000000000001");
    private static readonly Guid s_other = new("76000000-0000-0000-0000-000000000002");

    /// <summary>
    /// A receipt with an outcome that this build does not know is answered as the host wrote it, not as a failure.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_OutcomeThisBuildDoesNotKnow_AnswersTheReceiptAsTheHostWroteIt(CancellationToken cancellationToken)
    {
        // Arrange
        string written = Receipt(s_request, "deferred");
        ScriptedHost host = new ScriptedHost().Answer(200, written);
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        JsonElement receipt = await client.GetRequiredService<DesignerHost>().SendAsync(Envelope(), cancellationToken);

        // Assert
        await Assert.That(receipt.GetRawText()).IsEqualTo(written);
    }

    /// <summary>
    /// The envelope is sent as the caller built it, with the caller's request ID and without a member that is null.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_Envelope_IsSentAsTheCallerBuiltIt(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, Receipt(s_request, "applied"));
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        _ = await client.GetRequiredService<DesignerHost>().SendAsync(Envelope(), cancellationToken);

        // Assert
        await Assert.That((host.Requests.Single().Method, host.Requests.Single().Address.AbsolutePath, host.Requests.Single().Body))
            .IsEqualTo(("POST", "/api/designer/v1/requests",
                $$$"""{"type":"designer.save_domain","version":1,"requestId":"{{{s_request:D}}}","target":"{{{DesignerAddress.OfWorkspace(s_workspace)}}}","input":{"name":"Billing"}}"""));
    }

    /// <summary>
    /// A receipt of another request says nothing about this one, so its outcome is unknown.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_ReceiptOfAnotherRequest_ThrowsUnknownOutcome(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, Receipt(s_other, "applied"));

        // Act
        Failure failure = await SendAsync(host, cancellationToken);

        // Assert
        await Assert.That(failure).IsEqualTo(new Failure(nameof(DesignerStorageException), Unconfirmed, true, 0));
    }

    /// <summary>
    /// An answer that is no JSON is no receipt, so the outcome is unknown.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_AnswerThatIsNoJson_ThrowsUnknownOutcome(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, "<html>Signed out</html>", "text/html; charset=utf-8");

        // Act
        Failure failure = await SendAsync(host, cancellationToken);

        // Assert
        await Assert.That(failure).IsEqualTo(new Failure(nameof(DesignerStorageException), Unconfirmed, true, 0));
    }

    /// <summary>
    /// A host that does not answer in time may have run the request, so the outcome is unknown.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_HostDoesNotAnswerInTime_ThrowsUnknownOutcome(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().NeverAnswer();
        using var transport = new HostTransport(host, TimeSpan.FromMilliseconds(200));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        Task Send() => client.GetRequiredService<DesignerHost>().SendAsync(Envelope(), cancellationToken);

        // Assert
        DesignerStorageException? failure = await Assert.That(Send).ThrowsExactly<DesignerStorageException>();
        await Assert.That((failure!.Message, failure.OutcomeUnknown)).IsEqualTo((Unconfirmed, true));
    }

    /// <summary>
    /// A request that the caller cancels after it left may still be run, so the outcome is unknown.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_CancelledAfterItLeft_ThrowsUnknownOutcome(CancellationToken cancellationToken)
    {
        // Arrange
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedHost host = new ScriptedHost().Answer(async (_, token) =>
        {
            arrived.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("The wait ended without a cancellation.");
        });
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(30));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Act
        Task sent = client.GetRequiredService<DesignerHost>().SendAsync(Envelope(), cancellation.Token);
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await cancellation.CancelAsync();

        // Assert
        DesignerStorageException? failure = await Assert.That(() => sent).ThrowsExactly<DesignerStorageException>();
        await Assert.That((failure!.Message, failure.OutcomeUnknown)).IsEqualTo((Unconfirmed, true));
    }

    /// <summary>
    /// A token that the host refuses is renewed once, and the same request is sent again with the renewed token.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_TokenRefusedOnce_SendsTheSameRequestAgainWithTheRenewedToken(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401).Answer(200, Receipt(s_request, "applied"));
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport, new FixedHostTokens(ConnectedIndex.Token, RenewedToken));

        // Act
        JsonElement receipt = await client.GetRequiredService<DesignerHost>().SendAsync(Envelope(), cancellationToken);

        // Assert
        await Assert.That((receipt.GetProperty("outcome").GetString(), string.Join(",", host.Requests.Select(request => request.Token)),
                host.Requests.Select(request => request.Body).Distinct().Count()))
            .IsEqualTo(("applied", $"{ConnectedIndex.Token},{RenewedToken}", 1));
    }

    /// <summary>
    /// A host that refuses the signed-in person ran nothing, and says so as a refused access.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Send_Forbidden_ThrowsRefusedAccessWithAKnownOutcome(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(403);

        // Act
        Failure failure = await SendAsync(host, cancellationToken);

        // Assert
        await Assert.That(failure).IsEqualTo(new Failure(nameof(DesignerStorageException), Refused, false, 0));
    }

    /// <summary>
    /// A read that the host refuses for the signed-in person is a refused access, not a thing that does not exist.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_Forbidden_ThrowsRefusedAccessNotNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(403);

        // Act
        Failure failure = await ReadAsync(host, cancellationToken);

        // Assert
        await Assert.That(failure).IsEqualTo(new Failure(nameof(DesignerStorageException), Refused, false, 0));
    }

    /// <summary>
    /// A 404 on a host that states version 1 is a thing that does not exist.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_NotFoundOnAHostOfVersionOne_ThrowsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(404).Answer(200, """{"version":1}""");
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        Task Read() => client.GetRequiredKeyedService<IDesignerDefinitions>(DesignerStorage.Connected).ListDomainsAsync(s_workspace, cancellationToken);

        // Assert
        await Assert.That(Read).ThrowsExactly<DesignerNotFoundException>();
    }

    /// <summary>
    /// A host that states a newer version of the contract has removed or renamed something of version 1, so this build
    /// asks to be updated.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_NotFoundOnAHostOfANewerVersion_AsksToUpdateLocalEpic(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(404).Answer(200, """{"version":2}""");

        // Act
        Failure failure = await ReadAsync(host, cancellationToken);

        // Assert
        await Assert.That(failure).IsEqualTo(new Failure(nameof(DesignerStorageException), "The host speaks a newer version of the Designer API than this local Epic reads. Update local Epic.", false, 0));
    }

    /// <summary>
    /// A host without the answer about the contract does not offer the Designer API.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_NotFoundWithoutAContract_SaysTheApiIsNotOffered(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(404).Answer(404);

        // Act
        Failure failure = await ReadAsync(host, cancellationToken);

        // Assert
        await Assert.That(failure).IsEqualTo(new Failure(nameof(DesignerStorageException), "This host does not offer version 1 of the Designer API. Choose local storage to work on this PC.", false, 0));
    }

    /// <summary>
    /// A failure of the question about the contract says the host is unavailable, not that it lacks the API.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_NotFoundWhileTheContractFails_SaysTheHostFailed(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(404).Answer(500);

        // Act
        Failure failure = await ReadAsync(host, cancellationToken);

        // Assert
        await Assert.That(failure).IsEqualTo(new Failure(nameof(DesignerStorageException), "The connected Designer answered with status 500. Try again later.", false, 0));
    }

    /// <summary>
    /// A list larger than local Epic reads at once says so, instead of blaming the connection.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListDomains_AnswerLargerThanLocalEpicReads_SaysTheListIsTooLarge(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, new byte[(16 * 1024 * 1024) + 1], "application/json");

        // Act
        Failure failure = await ReadAsync(host, cancellationToken);

        // Assert
        await Assert.That(failure).IsEqualTo(new Failure(nameof(DesignerStorageException), "The list or model is too large to read from the connected Designer.", false, 0));
    }

    // Sends the envelope through the remote services of a PC on the scripted host, and keeps how it failed.
    private static Task<Failure> SendAsync(ScriptedHost host, CancellationToken cancellationToken) =>
        FailureAsync(host, client => client.GetRequiredService<DesignerHost>().SendAsync(Envelope(), cancellationToken));

    // Lists the domains through the remote services of a PC on the scripted host, and keeps how it failed.
    private static Task<Failure> ReadAsync(ScriptedHost host, CancellationToken cancellationToken) =>
        FailureAsync(host, client => client.GetRequiredKeyedService<IDesignerDefinitions>(DesignerStorage.Connected).ListDomainsAsync(s_workspace,
            cancellationToken));

    private static async Task<Failure> FailureAsync(ScriptedHost host, Func<ServiceProvider, Task> call)
    {
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);
        try
        {
            await call(client);
            return new("none", "", false, host.AnswersLeft);
        }
        catch (Exception error)
        {
            return new(error.GetType().Name, error.Message, error is DesignerStorageException { OutcomeUnknown: true }, host.AnswersLeft);
        }
    }

    private static RequestEnvelope Envelope() =>
        new(SaveDomainRequest.TypeName, 1, s_request, DesignerAddress.OfWorkspace(s_workspace), null,
            JsonSerializer.SerializeToElement(new { name = "Billing" }));

    private static string Receipt(Guid requestId, string outcome) =>
        $$"""{"type":"{{SaveDomainRequest.TypeName}}","version":1,"requestId":"{{requestId:D}}","outcome":"{{outcome}}","effects":[]}""";

    /// <summary>
    /// How a call failed.
    /// </summary>
    /// <param name="Type">The name of the type of the exception, or <c>none</c>.</param>
    /// <param name="Message">The message of the exception.</param>
    /// <param name="OutcomeUnknown">Whether the failure leaves the outcome of a request unknown.</param>
    /// <param name="AnswersLeft">The scripted answers that no request took.</param>
    private sealed record Failure(string Type, string Message, bool OutcomeUnknown, int AnswersLeft);
}
