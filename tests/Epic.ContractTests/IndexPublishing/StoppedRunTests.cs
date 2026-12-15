using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Mcp;
using Epic.Modules.Index.Publishing;
using Epic.Requests;
using Epic.Testing;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Covers what the receipt of a run says that stopped before its end, after it stored a part: why it stopped, how long
/// to wait for what is left, and nothing that is untrue for what came before.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class StoppedRunTests
{
    // What the adapter says about the one request that failed. For the run that this request was a part of it is not true.
    private const string AboutOneRequest = "Nothing was read or stored, so send it again.";

    /// <summary>
    /// A run that stored a document and then lost the host, its sign-in or its turn says so in its own words, and does not
    /// repeat that nothing was stored.
    /// </summary>
    /// <param name="cause">What stopped the run.</param>
    /// <param name="expected">How the message starts.</param>
    [Test]
    [Arguments("host gone", "The host could not be reached any more")]
    [Arguments("sign-in changed", "Somebody signed in again on this PC while this ran")]
    [Arguments("sign-in not renewed", "The sign-in for the host could not be used any more")]
    [Arguments("other storage", "The transfer stopped before it finished. Check the completed steps before continuing.")]
    [Arguments("access denied", "The transfer stopped because access was refused.")]
    [Arguments("throttled", "The host is handling too many requests, so this stopped before its end. Wait a minute")]
    [Arguments("throttled with a time", "The host is handling too many requests, so this stopped before its end. Wait 7 seconds")]
    public async Task Of_ARunThatStoredAPartAndStopped_SaysWhyAndNotThatNothingWasStored(string cause, string expected)
    {
        // Arrange
        static IndexStorageException Host(IndexStorageFailureReason reason) => new(AboutOneRequest) { Reason = reason };
        Exception stopped = cause switch
        {
            "host gone" => Host(IndexStorageFailureReason.HostUnreachable),
            "sign-in changed" => Host(IndexStorageFailureReason.SignInChanged),
            "sign-in not renewed" => Host(IndexStorageFailureReason.SignInUnavailable),
            "other storage" => new IndexStorageException(AboutOneRequest),
            "access denied" => new IndexAccessDeniedException(AboutOneRequest),
            "throttled" => new IndexThrottledException(AboutOneRequest, null),
            _ => new IndexThrottledException(AboutOneRequest, TimeSpan.FromSeconds(7))
        };
        TransferStep document = TransferSamples.OfDocument();
        TransferStep next = TransferSamples.OfDocument(id: "1234abcd");
        var run = new TransferRun(PairingTexts.IndexNotMadeOnTheHost, CancellationToken.None);

        // Act
        await run.StepAsync(document, document.Folder, () => Task.FromResult(document));
        await run.StepAsync(next, next.Folder, () => throw stopped);
        await run.StepAsync(TransferSamples.OfDossier(), null, () => throw new InvalidOperationException("The run should have stopped."));
        IndexTransfer transfer = TransferSamples.Run(run.Steps, run.Stopped);
        RequestReceipt receipt = TransferReceipts.Of(TransferVocabulary.Publish, Guid.NewGuid(), transfer);
        var view = LocalCopyTransferResult.From(transfer,
            TransferReceipts.StopMessage(transfer, TransferReceipts.Stopped(transfer)!.Failure));

        // Assert
        await Assert.That((receipt.Outcome, receipt.Retry)).IsEqualTo((RequestOutcome.PartlyApplied, (RequestRetry?)RequestRetry.Refresh));
        await Assert.That(receipt.Message).StartsWith(expected);
        await Assert.That(receipt.Message).DoesNotContain("Nothing was");
        await Assert.That(receipt.Failure!.Message).IsEqualTo(receipt.Message);
        await Assert.That(view.Stopped).IsEqualTo(receipt.Message);
        await Assert.That(receipt.Effects[1].Reason).IsEqualTo("The transfer failed at this step.");
        await Assert.That(view.Steps[1].Reason).IsEqualTo(receipt.Effects[1].Reason);
        await Assert.That(view.Steps[2].Reason).IsEqualTo(PairingTexts.RunStopped);
        await Assert.That(transfer.Unattempted).IsEqualTo(1);
    }

    /// <summary>
    /// A plan no longer describes the local copy even when the changed document was the very first step.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Of_LocalContentChangedSinceComparison_RequiresAnotherPreview(bool stored)
    {
        // Arrange
        var changed = new IndexRuleException(PairingTexts.ChangedSinceComparison, PairingRefusals.Plan);
        TransferStep left = TransferSamples.OfDocument(TransferFate.Left);
        IndexTransfer transfer = TransferSamples.Run(stored ? [TransferSamples.OfFolder(), left] : [left], changed) with
        {
            ComparisonPassed = true,
            FellShort = true
        };

        // Act
        RequestReceipt receipt = TransferReceipts.Of(TransferVocabulary.Publish, Guid.NewGuid(), transfer);

        // Assert
        await Assert.That(receipt.Retry).IsEqualTo(RequestRetry.Refresh);
        await Assert.That(receipt.Next).IsEqualTo(TransferVocabulary.Publish.AfterStop);
        await Assert.That(receipt.Message).IsEqualTo(PairingTexts.ChangedSinceComparison);
        await Assert.That(receipt.Outcome).IsEqualTo(stored ? RequestOutcome.PartlyApplied : RequestOutcome.Rejected);
    }

    /// <summary>
    /// The budget for writes to the host earns one write at a time. The receipt gives the time after which everything that
    /// is left fits, and when that is more than the budget ever holds, how many fit then.
    /// </summary>
    /// <param name="left">How many things the run did not reach.</param>
    /// <param name="expected">The end of the message.</param>
    [Test]
    [Arguments(1, "Wait 3 seconds, then go on with the rest.")]
    [Arguments(4, "Wait 12 seconds, then go on with the rest.")]
    [Arguments(20, "Wait 60 seconds, then go on with the rest.")]
    [Arguments(80, "Wait 60 seconds, then go on: the next 20 of the 80 that are left can go then.")]
    public async Task Of_ARunThatSpentTheBudget_GivesTheTimeForWhatIsLeft(int left, string expected)
    {
        // Arrange
        TransferStep[] steps =
        [
            TransferSamples.OfFolder(),
            .. Enumerable.Range(0, left).Select(number => TransferSamples.OfDocument(TransferFate.Left, $"d{number:D7}") with { Reason = PairingTexts.RunStopped }),
            TransferSamples.LeftDocument
        ];
        IndexTransfer transfer = TransferSamples.Run(steps, new ShareBudgetExceededException(TimeSpan.FromSeconds(3), 20, TimeSpan.FromSeconds(3)));

        // Act
        RequestReceipt receipt = TransferReceipts.Of(TransferVocabulary.Publish, Guid.NewGuid(), transfer);

        // Assert
        await Assert.That(receipt.Message).IsEqualTo("The limit on writes to the host was reached before everything was sent. " + expected);
    }

    /// <summary>
    /// A count of two remaining folders cannot tell the caller where the host stopped.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C28")]
    public async Task Of_ThrottledFolder_DistinguishesTheFailedAndUnattemptedWrites()
    {
        var run = new TransferRun(PairingTexts.IndexNotMadeOnTheHost, CancellationToken.None);
        TransferStep first = TransferSamples.OfFolder();
        TransferStep second = first with { Id = "Evidence", Name = "Evidence" };
        TransferStep third = first with { Id = "Notes", Name = "Notes" };
        await run.StepAsync(first, null, () => Task.FromResult(first));
        await run.StepAsync(second, null, () => throw new IndexThrottledException(AboutOneRequest, null));
        await run.StepAsync(third, null, () => throw new InvalidOperationException("The run should have stopped."));
        IndexTransfer transfer = TransferSamples.Run(run.Steps, run.Stopped);

        RequestReceipt receipt = TransferReceipts.Of(TransferVocabulary.Publish, Guid.NewGuid(), transfer);
        var view = LocalCopyTransferResult.From(transfer, receipt.Message);

        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.PartlyApplied);
        await Assert.That(receipt.Effects.Select(effect => (effect.Kind, effect.Name, effect.Reason))).IsEquivalentTo(new[]
        {
            ("sent_folder", (string?)"Decisions", (string?)null),
            ("left_folder", "Evidence", PairingTexts.StepFailed),
            ("left_folder", "Notes", PairingTexts.RunStopped)
        }, CollectionOrdering.Matching);
        await Assert.That(receipt.Effects.Select(effect => (effect.Name, effect.Reason))).IsEquivalentTo(
            view.Steps.Select(step => ((string?)step.Name, step.Reason)), CollectionOrdering.Matching);
    }

    /// <summary>
    /// A lost reply can leave the folder on the host. The message names it.
    /// </summary>
    [Test]
    public async Task Of_ARunWhoseAnswerForAFolderWasLost_NamesTheFolder()
    {
        // Arrange
        IndexTransfer transfer = TransferSamples.Run([TransferSamples.OfFolder(TransferFate.Unconfirmed), TransferSamples.OfDocument(TransferFate.Left)],
            new IndexCommitUnknownException("The host did not confirm this write.", new IOException()));

        // Act
        RequestReceipt receipt = TransferReceipts.Of(TransferVocabulary.Publish, Guid.NewGuid(), transfer);

        // Assert
        await Assert.That((receipt.Outcome, receipt.Message)).IsEqualTo((RequestOutcome.Unknown,
            "The answer to the last write was lost, so the folder \"Decisions\" may or may not be stored. Nothing was tried after it."));
    }

    /// <summary>
    /// A thing that is not as it was compared leaves nothing to mend in the request. The advice is to run it again.
    /// </summary>
    [Test]
    public async Task Of_ARunThatLeftAThingThatChangedSinceTheComparison_SaysToRunItAgain()
    {
        // Arrange
        IndexTransfer transfer = TransferSamples.Run([TransferSamples.OfLeftDossier() with { Reason = PairingTexts.ChangedOnTheHostSinceComparison }]) with
        {
            FellShort = true,
            ComparisonPassed = true
        };

        // Act
        RequestReceipt receipt = TransferReceipts.Of(TransferVocabulary.Fetch, Guid.NewGuid(), transfer);

        // Assert
        await Assert.That((receipt.Outcome, receipt.Retry, receipt.Next)).IsEqualTo((RequestOutcome.Rejected, (RequestRetry?)RequestRetry.Refresh,
            (string?)TransferVocabulary.Fetch.AfterStop));
    }
}
