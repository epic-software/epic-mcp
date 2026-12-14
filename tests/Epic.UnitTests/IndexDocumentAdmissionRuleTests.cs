using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Pins how <see cref="DocumentAdmission.Decide"/> judges a new document from what a storage retains: the index
/// first, then the identity, then the folder, then the filename.
/// </summary>
public sealed class IndexDocumentAdmissionRuleTests
{
    private const string Digest = "92969CCDE309B909E76073DD211B0EFEF81CEA936C2E8B45B417C8ED57BF0214";
    private const string OtherDigest = "8C946B86DE41FE454089C6282452DD09CDE6E2ACCB5C74DA7A66EFB8683401B4";
    private static readonly Guid FolderId = new("30000000-0000-0000-0000-000000000003");
    private static readonly Guid ChosenFolderId = new("40000000-0000-0000-0000-000000000004");
    private static readonly IndexEntry Index = new(new Guid("10000000-0000-0000-0000-000000000001"), "research", "Research", "Notes");
    private static readonly RetainedDocument Retained =
        new(new IndexDocument("7k3m9q2d", FolderId, "Evidence", "Measured", 14, "Evidence.md"), Digest);

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_IndexMissing_IsRefusedAsIndexMissing()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(null, null, null, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.ById(ChosenFolderId));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Refused(DocumentRefusal.IndexMissing));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_IndexMissingWithEveryOtherFactSet_IsRefusedAsIndexMissing()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(null, Retained, FolderId, FileNameTaken: true);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.Named("Evidence", MakeWhenMissing: true));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Refused(DocumentRefusal.IndexMissing));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_IdentityRetainedWithTheSameDigest_IsAlreadyThereWithTheRetainedDocument()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, Retained, FolderId, FileNameTaken: true);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.ById(FolderId));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.AlreadyThere(Retained.Document));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_IdentityRetainedWithAnotherDigest_IsRefusedAsIdentityUsed()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, Retained, FolderId, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, OtherDigest, new FolderChoice.ById(FolderId));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Refused(DocumentRefusal.IdentityUsed));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_IdentityRetainedWithTheSameDigestAndFolderMissing_IsAlreadyThere()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, Retained, null, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.ById(ChosenFolderId));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.AlreadyThere(Retained.Document));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_IdentityRetainedWithAnotherDigestAndFolderMissing_IsRefusedAsIdentityUsed()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, Retained, null, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, OtherDigest, new FolderChoice.Named("Evidence", MakeWhenMissing: false));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Refused(DocumentRefusal.IdentityUsed));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_FolderChosenByIdMissing_IsRefusedAsFolderMissing()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, null, null, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.ById(ChosenFolderId));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Refused(DocumentRefusal.FolderMissing));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_NamedFolderMissingThatIsMadeWhenMissing_IsAdmittedWithoutAFolderId()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, null, null, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.Named("Evidence", MakeWhenMissing: true));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Admit(Index, FolderId: null));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_NamedFolderMissingThatIsNotMadeWhenMissing_IsRefusedAsFolderMissing()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, null, null, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.Named("Evidence", MakeWhenMissing: false));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Refused(DocumentRefusal.FolderMissing));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_FileNameTakenInTheRetainedFolder_IsRefusedAsFileNameTaken()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, null, FolderId, FileNameTaken: true);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.Named("Evidence", MakeWhenMissing: true));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Refused(DocumentRefusal.FileNameTaken));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_FreeFileNameInAFolderChosenById_IsAdmittedIntoThatFolder()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, null, FolderId, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.ById(FolderId));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Admit(Index, FolderId));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Decide_FreeFileNameInARetainedNamedFolderThatIsMadeWhenMissing_IsAdmittedIntoTheRetainedFolder()
    {
        // Arrange
        var facts = new DocumentAdmissionFacts(Index, null, FolderId, FileNameTaken: false);

        // Act
        DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, Digest, new FolderChoice.Named("Evidence", MakeWhenMissing: true));

        // Assert
        await Assert.That(decision).IsEqualTo(new DocumentAdmissionDecision.Admit(Index, FolderId));
    }
}
