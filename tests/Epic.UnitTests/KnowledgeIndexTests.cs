using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// The bounds of a new index. A list of indexes is one answer, so what one index adds to it has a limit.
/// </summary>
public sealed class KnowledgeIndexTests
{
    private static readonly Guid s_workspace = new("50000000-0000-0000-0000-0000000000b1");

    [Test]
    [EpicRequirement("REQ-C23")]
    [Arguments(KnowledgeIndex.MaximumTitleLength, 0)]
    [Arguments(1, KnowledgeIndex.MaximumDescriptionLength)]
    [Arguments(KnowledgeIndex.MaximumTitleLength, KnowledgeIndex.MaximumDescriptionLength)]
    public async Task Create_TitleAndDescriptionWithinTheBounds_CreatesTheIndexWithThem(int titleLength, int descriptionLength)
    {
        // Arrange
        var title = new string('t', titleLength);
        var description = new string('d', descriptionLength);

        // Act
        var index = KnowledgeIndex.Create(s_workspace, "research", title, description);

        // Assert
        await Assert.That((index.Title, index.Description)).IsEqualTo((title, description));
    }

    [Test]
    [EpicRequirement("REQ-C23")]
    [Arguments(KnowledgeIndex.MaximumTitleLength + 1, 0, "title", "Use a title of up to 200 characters.")]
    [Arguments(1, KnowledgeIndex.MaximumDescriptionLength + 1, "description", "Use a description of up to 2000 characters.")]
    public async Task Create_TitleOrDescriptionOverItsBound_IsRefusedWithTheBound(int titleLength, int descriptionLength, string member,
        string message)
    {
        // Arrange
        var title = new string('t', titleLength);
        var description = new string('d', descriptionLength);

        // Act
        Func<KnowledgeIndex> act = () => KnowledgeIndex.Create(s_workspace, "research", title, description);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Member, refusal.Message)).IsEqualTo((member, message));
    }

    [Test]
    [EpicRequirement("REQ-C23")]
    public async Task CreateFolder_NameOfTheLongestLength_CreatesTheFolder()
    {
        // Arrange
        var index = KnowledgeIndex.Create(s_workspace, "research", "Research", "");
        var name = new string('n', Folder.MaximumNameLength);

        // Act
        Folder folder = index.CreateFolder(name);

        // Assert
        await Assert.That(folder.Name).IsEqualTo(name);
    }

    [Test]
    [EpicRequirement("REQ-C23")]
    public async Task CreateFolder_NameOverTheBound_IsRefusedWithTheBoundAndAddsNoFolder()
    {
        // Arrange
        var index = KnowledgeIndex.Create(s_workspace, "research", "Research", "");

        // Act
        Func<Folder> act = () => index.CreateFolder(new string('n', Folder.MaximumNameLength + 1));

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Member, refusal.Message, index.Folders.Count)).IsEqualTo(("name", "Use a folder name of up to 255 characters.", 0));
    }
}
