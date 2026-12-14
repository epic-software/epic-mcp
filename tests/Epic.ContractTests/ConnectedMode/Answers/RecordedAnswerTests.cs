using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index;
using Epic.Requests;
using Epic.Testing;

namespace Epic.ContractTests.ConnectedMode.Answers;

/// <summary>
/// Changes one member at a time of each good answer that a host is recorded to give, and checks what local Epic makes
/// of it. A host is another program that other people run, so an answer is believed only where it fits the request.
/// </summary>
/// <remarks>
/// <para>
/// Without an entry in <see cref="AnswerMembers"/> a changed member makes a read fail and leaves a write unknown. A
/// write must never end as rejected here: the host may have stored it, and a caller who hears "rejected" sends it
/// again under a new ID. So a new operation or a new member fails these tests until someone decided about it.
/// </para>
/// <para>
/// Not covered: answers that are no JSON, such as the bytes of a document, the failure answers of a host, a host that
/// repeats the access token in a good answer, the answer about the contract, and a list that names a next page. Those
/// have tests of their own.
/// </para>
/// </remarks>
public sealed class RecordedAnswerTests
{
    /// <summary>
    /// The operations whose good answer is a JSON record.
    /// </summary>
    /// <returns>The names, as the contract gives them.</returns>
    public static IEnumerable<string> Operations() => AnswerPlay.All.Keys;

    /// <summary>
    /// Every change of one member ends as the table says, or as the rule says where the table is silent.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    [MethodDataSource(nameof(Operations))]
    public async Task Answer_WithOneMemberChanged_IsBelievedOnlyWhereTheTableSaysSo(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        AnswerPlay play = AnswerPlay.All[operation];
        JsonObject good = play.Answer();
        List<string> differences = [];
        HashSet<string> used = [];

        // Act
        foreach (AnswerChange change in AnswerChange.Of(good))
        {
            string expected = AnswerMembers.Expected(operation, change, play.Writes, used);
            string actual = await OutcomeAsync(play, change.ApplyTo(good), cancellationToken);
            if (actual != expected)
            {
                differences.Add($"{operation} {change.Member} {change.Kind}: expected {expected}, was {actual}");
            }
        }

        // Assert
        await Assert.That(string.Join('\n', differences)).IsEqualTo("");
        await Assert.That(AnswerMembers.Of(operation).Except(used)).IsEmpty().Because("an entry of the table that no change reaches says nothing");
    }

    /// <summary>
    /// The recorded answer itself is taken, so a refusal above comes from the changed member and from nothing else.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C01")]
    [MethodDataSource(nameof(Operations))]
    public async Task Answer_AsItIsRecorded_IsTaken(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        AnswerPlay play = AnswerPlay.All[operation];

        // Act
        string actual = await OutcomeAsync(play, play.Answer(), cancellationToken);

        // Assert
        await Assert.That(actual).IsEqualTo(AnswerMembers.Taken);
    }

    /// <summary>
    /// An operation of the contract is played here, or is listed as one whose answer is no JSON.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C12")]
    public async Task Contract_EveryOperation_HasARecordedAnswerThatIsPlayed()
    {
        // Arrange
        string[] textOrBytes = [IndexContractOperations.ReadDocument, IndexContractOperations.ReadDocumentOriginal, IndexContractOperations.ReadDossierSource];

        // Act
        IEnumerable<string> played = AnswerPlay.All.Keys.Concat(textOrBytes);

        // Assert
        await Assert.That(played).IsEquivalentTo(IndexContractOperations.All);
    }

    /// <summary>
    /// A member that every recorded answer leaves null has a value that the test above puts in its place.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C12")]
    public async Task Recordings_AMemberThatIsAlwaysNull_HasAValueToChange()
    {
        // Arrange
        ILookup<string, bool> members = IndexApiExchange.Numbered().Select(IndexApiExchange.Read)
            .Select(static exchange => exchange["answer"]!.AsObject())
            .Where(static answer => answer["status"]!.GetValue<int>() == 200 && answer["body"] is JsonObject)
            .SelectMany(static answer => AnswerChange.Members(answer["body"]!))
            .ToLookup(static member => member.Name, static member => member.HasValue);

        // Act
        IEnumerable<string> alwaysNull = members.Where(static member => !member.Any(static hasValue => hasValue)).Select(static member => member.Key);

        // Assert
        await Assert.That(AnswerPlay.Samples.Keys).IsEquivalentTo(alwaysNull);
    }

    private static async Task<string> OutcomeAsync(AnswerPlay play, JsonObject answer, CancellationToken cancellationToken)
    {
        ScriptedHost host = play.AsksForTheContract
            ? new ScriptedHost().Answer(200, IndexApiExchange.Read("22-contract")["answer"]!["body"]!.ToJsonString())
            : new ScriptedHost();

        // A list that names a next page is asked for it. That page is the recorded one, which is the last.
        host.Answer(200, answer.ToJsonString()).Answer(200, play.Answer().ToJsonString());
        await using var index = new ConnectedIndex(host);
        try
        {
            await play.Call(index, cancellationToken);
            return AnswerMembers.Taken;
        }
        catch (Exception error) when (IndexFailures.Classify(error) is { } failure)
        {
            return failure switch
            {
                { Failure: ModuleFailure.OutcomeUnknown } => AnswerMembers.Unknown,
                { Failure: ModuleFailure.Unavailable } when !play.Writes => AnswerMembers.Refused,
                _ => $"{failure.Failure} {failure.WriteOutcome}".Trim()
            };
        }
    }
}
