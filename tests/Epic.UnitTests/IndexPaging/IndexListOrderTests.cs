using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Checks the functions that put a whole list, joined from the pages of a host, in the order that a local read gives
/// it: workspaces and folders by name, indexes and documents by title, each with the identity that decides a tie.
/// </summary>
public sealed class IndexListOrderTests
{
    private static readonly Guid s_workspaceOne = new("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_workspaceTwo = new("40000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_workspaceThree = new("40000000-0000-0000-0000-0000000000a3");
    private static readonly Guid s_folderOne = new("40000000-0000-0000-0000-0000000000b1");
    private static readonly Guid s_folderTwo = new("40000000-0000-0000-0000-0000000000b2");
    private static readonly Guid s_folderThree = new("40000000-0000-0000-0000-0000000000b3");

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task InNameOrder_WorkspacesInAnotherOrderWithATieOnTheName_AreByNameByOrdinalThenByID()
    {
        // Arrange
        var archive = new IndexWorkspace(s_workspaceOne, "archive", "archive");
        var fieldThree = new IndexWorkspace(s_workspaceThree, "field-three", "Field");
        var fieldTwo = new IndexWorkspace(s_workspaceTwo, "field-two", "Field");

        // Act
        IndexWorkspace[] ordered = IndexWorkspace.InNameOrder([archive, fieldThree, fieldTwo]);

        // Assert
        await Assert.That(ordered).IsEquivalentTo([fieldTwo, fieldThree, archive], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task InTitleOrder_IndexesInAnotherOrderWithTiesOnTheTitleAndTheKey_AreByTitleByOrdinalThenByKeyThenByWorkspace()
    {
        // Arrange
        var alpha = new IndexEntry(s_workspaceOne, "k1", "alpha", "");
        var muThree = new IndexEntry(s_workspaceOne, "k3", "Mu", "");
        var muTwoInWorkspaceTwo = new IndexEntry(s_workspaceTwo, "k2", "Mu", "");
        var muTwoInWorkspaceOne = new IndexEntry(s_workspaceOne, "k2", "Mu", "");

        // Act
        IndexEntry[] ordered = IndexEntry.InTitleOrder([alpha, muThree, muTwoInWorkspaceTwo, muTwoInWorkspaceOne]);

        // Assert
        await Assert.That(ordered).IsEquivalentTo([muTwoInWorkspaceOne, muTwoInWorkspaceTwo, muThree, alpha], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A name is compared by ordinal, as a local database compares the bytes of a text: an uppercase letter comes
    /// before every lowercase one.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task InNameOrder_FoldersInAnotherOrderWithATieOnTheName_AreByNameByOrdinalThenByID()
    {
        // Arrange
        var notes = new IndexFolder(s_folderOne, s_workspaceOne, "research", "notes");
        var sourcesThree = new IndexFolder(s_folderThree, s_workspaceOne, "research", "Sources");
        var sourcesTwo = new IndexFolder(s_folderTwo, s_workspaceOne, "research", "Sources");

        // Act
        IndexFolder[] ordered = IndexFolder.InNameOrder([notes, sourcesThree, sourcesTwo]);

        // Assert
        await Assert.That(ordered).IsEquivalentTo([sourcesTwo, sourcesThree, notes], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task InTitleOrder_DocumentsInAnotherOrderWithATieOnTheTitle_AreByTitleByOrdinalThenByID()
    {
        // Arrange
        var alpha = new IndexDocument("0123abca", s_folderOne, "alpha", "", 10, "alpha.md");
        var muC = new IndexDocument("0123abcc", s_folderOne, "Mu", "", 10, "mu-c.md");
        var muB = new IndexDocument("0123abcb", s_folderOne, "Mu", "", 10, "mu-b.md");

        // Act
        IndexDocument[] ordered = IndexDocument.InTitleOrder([alpha, muC, muB]);

        // Assert
        await Assert.That(ordered).IsEquivalentTo([muB, muC, alpha], CollectionOrdering.Matching);
    }
}
