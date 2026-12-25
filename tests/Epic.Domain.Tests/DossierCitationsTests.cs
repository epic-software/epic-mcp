using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.Domain.Tests;

/// <summary>
/// Pins the quotation rule of a dossier: citations are gathered by the document they cite, and every quoted passage is
/// held word for word by a document that the index holds.
/// </summary>
public sealed class DossierCitationsTests
{
    private const string Markdown = "# Findings\n\nThe pump runs at 40 litres a minute.\nIt is quiet.\n";
    private static readonly Guid DossierId = new("50000000-0000-0000-0000-000000000005");
    private static readonly Guid FirstStatementId = new("70000000-0000-0000-0000-000000000007");
    private static readonly Guid SecondStatementId = new("71000000-0000-0000-0000-000000000071");
    private static readonly DocumentId Notes = new("7k3m9q2d");
    private static readonly DocumentId Logbook = new("9x4p2r7t");
    private static readonly DateTimeOffset RetrievedAt = new(2026, 11, 2, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ByDocument_StatementsCitingDocumentsAndAnExternalSource_GroupsTheDocumentCitationsInTheOrderOfFirstUse()
    {
        // Arrange
        SourceReference firstNotes = Reference("40 litres a minute", Notes);
        SourceReference external = Reference("pump manual", documentId: null);
        SourceReference logbook = Reference("checked on Monday", Logbook);
        SourceReference secondNotes = Reference("It is quiet.", Notes);
        StatementRevision[] statements =
        [
            new(DossierId, FirstStatementId, "The pump runs.", [firstNotes, external], CreatedAt),
            new(DossierId, SecondStatementId, "The pump is quiet.", [logbook, secondNotes], CreatedAt)
        ];

        // Act
        IReadOnlyList<DocumentCitations> cited = DossierCitations.ByDocument(statements);

        // Assert
        await Assert.That(cited.Select(static citations => citations.Document)).IsEquivalentTo(new[] { Notes, Logbook }, CollectionOrdering.Matching);
        await Assert.That(cited[0].Citations).IsEquivalentTo(
            new[] { new StatementCitation(FirstStatementId, firstNotes), new StatementCitation(SecondStatementId, secondNotes) },
            CollectionOrdering.Matching);
        await Assert.That(cited[1].Citations).IsEquivalentTo(new[] { new StatementCitation(SecondStatementId, logbook) }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ByDocument_StatementsWithoutADocumentSource_IsEmpty()
    {
        // Arrange
        StatementRevision[] statements =
        [
            new(DossierId, FirstStatementId, "The pump runs.", [Reference("pump manual", documentId: null)], CreatedAt)
        ];

        // Act
        IReadOnlyList<DocumentCitations> cited = DossierCitations.ByDocument(statements);

        // Assert
        await Assert.That(cited).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-domain")]
    [Arguments("The pump runs at 40 litres a minute.")]
    [Arguments("40 litres a minute.\nIt is quiet.")]
    public async Task RequireQuoted_PassageThatTheDocumentHolds_Passes(string passage)
    {
        // Arrange
        DocumentCitations cited = new(Notes, [new StatementCitation(FirstStatementId, Reference(passage, Notes))]);

        // Act
        Action act = () => DossierCitations.RequireQuoted(cited, Markdown);

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test]
    [EpicRequirement("index-domain")]
    [Arguments("The pump runs at 40  litres a minute.")]
    [Arguments("The pump runs at 40 Litres a minute.")]
    [Arguments("40 litres a minute.\r\nIt is quiet.")]
    public async Task RequireQuoted_PassageThatDiffersInASpaceACharacterOrALineEnding_ThrowsRuleThatTheDocumentDoesNotHoldIt(string passage)
    {
        // Arrange
        DocumentCitations cited = new(Notes, [new StatementCitation(FirstStatementId, Reference(passage, Notes))]);

        // Act
        Action act = () => DossierCitations.RequireQuoted(cited, Markdown);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo(NotHeld(FirstStatementId));
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task RequireQuoted_LaterCitationThatTheDocumentDoesNotHold_ThrowsRuleNamingItsStatement()
    {
        // Arrange
        DocumentCitations cited = new(Notes,
        [
            new StatementCitation(FirstStatementId, Reference("40 litres a minute", Notes)),
            new StatementCitation(SecondStatementId, Reference("It is loud.", Notes))
        ]);

        // Act
        Action act = () => DossierCitations.RequireQuoted(cited, Markdown);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo(NotHeld(SecondStatementId));
    }

    /// <summary>
    /// The text and the passage repeat the same eight characters and differ only near the end of the passage. A search that starts over at
    /// every place compares the product of both lengths and would outlast the time limit by far.
    /// </summary>
    [Test]
    [Timeout(30_000)]
    [EpicRequirement("index-domain")]
    public async Task RequireQuoted_RepeatingTextAndPassageThatDiffersAtItsEnd_IsRefusedInTheTimeOfReadingTheText(CancellationToken cancellationToken)
    {
        // Arrange
        const string Repeated = "aaaaaaab";
        string text = string.Concat(Enumerable.Repeat(Repeated, 1_500_000));
        string passage = string.Concat(Enumerable.Repeat(Repeated, 500_000)) + "aaacaaab";
        DocumentCitations cited = new(Notes, [new StatementCitation(FirstStatementId, Reference(passage, Notes))]);

        // Act
        Action act = () => DossierCitations.RequireQuoted(cited, text, cancellationToken);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo(NotHeld(FirstStatementId));
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task RequireQuoted_CancelledBeforeTheScan_ThrowsOperationCanceled()
    {
        // Arrange
        DocumentCitations cited = new(Notes, [new StatementCitation(FirstStatementId, Reference("It is quiet.", Notes))]);

        // Act
        Action act = () => DossierCitations.RequireQuoted(cited, Markdown, new CancellationToken(canceled: true));

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
    }

    /// <summary>
    /// Short texts over two letters repeat themselves, so both ways of the search are taken. Each answer is that of the
    /// ordinal search of the runtime.
    /// </summary>
    [Test]
    [EpicRequirement("index-domain")]
    public async Task RequireQuoted_ManyRepeatingTexts_AnswersAsAnOrdinalSearch()
    {
        // Arrange
        var random = new Random(20261225);
        List<string> differences = [];
        int held = 0;

        // Act
        for (int round = 0; round < 20_000; round++)
        {
            string text = Letters(random.Next(1, 120));
            string passage = random.Next(3) == 0 ? Part(text) : Letters(random.Next(1, 24));
            bool expected = text.Contains(passage, StringComparison.Ordinal);
            held += expected ? 1 : 0;
            if (Holds(text, passage) != expected)
            {
                differences.Add($"{passage} in {text}");
            }
        }

        // Assert
        await Assert.That(differences).IsEmpty();
        await Assert.That(held).IsBetween(1_000, 19_000);

        string Letters(int length) => string.Create(length, random, static (letters, source) =>
        {
            for (int index = 0; index < letters.Length; index++)
            {
                letters[index] = source.Next(8) == 0 ? 'b' : 'a';
            }
        });

        string Part(string text)
        {
            int start = random.Next(text.Length);
            return text.Substring(start, random.Next(1, text.Length - start + 1));
        }

        static bool Holds(string text, string passage)
        {
            try
            {
                DossierCitations.RequireQuoted(new(Notes, [new StatementCitation(FirstStatementId, Reference(passage, Notes))]), text);
                return true;
            }
            catch (IndexRuleException)
            {
                return false;
            }
        }
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task RequireQuoted_DocumentThatTheIndexDoesNotHold_ThrowsRuleThatItIsUnavailable()
    {
        // Arrange
        DocumentCitations cited = new(Notes,
        [
            new StatementCitation(SecondStatementId, Reference("40 litres a minute", Notes)),
            new StatementCitation(FirstStatementId, Reference("It is quiet.", Notes))
        ]);

        // Act
        Action act = () => DossierCitations.RequireQuoted(cited, null);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo(
            $"Statement {SecondStatementId} cites document 7k3m9q2d, which is unavailable in this index.");
    }

    private static string NotHeld(Guid statementId) =>
        $"Statement {statementId} quotes a passage that document 7k3m9q2d does not hold. " +
        "Quote the text of the document exactly, with its spaces and line endings.";

    private static SourceReference Reference(string passage, DocumentId? documentId) =>
        new("Field notes", "notes.md#flow", passage, RetrievedAt, documentId: documentId);
}
