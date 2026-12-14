using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Pins the refusal an upload gets for each rule that keeps its document out, whether it is read from the rule, from a
/// decision or from a staging, and that a document already there is an identity collision for an upload.
/// </summary>
public sealed class IndexUploadRejectionTests
{
    private static readonly IndexDocument Document =
        new("7k3m9q2d", new Guid("30000000-0000-0000-0000-000000000003"), "Evidence", "Measured", 14, "Evidence.md");

    public static IEnumerable<Func<(DocumentRefusal Reason, UploadRejection Expected)>> Refusals()
    {
        yield return () => (DocumentRefusal.IdentityUsed, new UploadRejection.IdentityCollision());
        yield return () => (DocumentRefusal.IndexMissing, new UploadRejection.DestinationMissing(IndexFailures.IndexUnavailable));
        yield return () => (DocumentRefusal.FolderMissing, new UploadRejection.DestinationMissing(DocumentAdmission.FolderUnavailable));
        yield return () => (DocumentRefusal.FileNameTaken, new UploadRejection.Conflict(DocumentAdmission.FileNameTaken));
    }

    [Test]
    [EpicRequirement("index-upload")]
    [MethodDataSource(nameof(Refusals))]
    public async Task ToUploadRejection_Refusal_IsTheRejectionOfItsRule(DocumentRefusal reason, UploadRejection expected)
    {
        // Arrange

        // Act
        var rejection = DocumentAdmission.ToUploadRejection(reason);

        // Assert
        await Assert.That(rejection).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ToUploadRejection_RefusalWithoutARule_ThrowsInvalidOperation()
    {
        // Arrange
        var reason = (DocumentRefusal)99;

        // Act
        Func<UploadRejection> act = () => DocumentAdmission.ToUploadRejection(reason);

        // Assert
        InvalidOperationException error = (await Assert.That(act).ThrowsExactly<InvalidOperationException>())!;
        await Assert.That(error.Message).IsEqualTo("The refusal 99 has no answer for an upload.");
    }

    [Test]
    [EpicRequirement("index-upload")]
    [MethodDataSource(nameof(Refusals))]
    public async Task ToUploadRejection_RefusedDecision_IsTheRejectionOfItsRule(DocumentRefusal reason, UploadRejection expected)
    {
        // Arrange
        DocumentAdmissionDecision decision = new DocumentAdmissionDecision.Refused(reason);

        // Act
        var rejection = decision.ToUploadRejection();

        // Assert
        await Assert.That(rejection).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ToUploadRejection_DecisionAlreadyThere_IsAnIdentityCollision()
    {
        // Arrange
        DocumentAdmissionDecision decision = new DocumentAdmissionDecision.AlreadyThere(Document);

        // Act
        var rejection = decision.ToUploadRejection();

        // Assert
        await Assert.That(rejection).IsEqualTo(new UploadRejection.IdentityCollision());
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ToUploadRejection_AdmittedDecision_IsNull()
    {
        // Arrange
        DocumentAdmissionDecision decision = new DocumentAdmissionDecision.Admit(
            new(new Guid("10000000-0000-0000-0000-000000000001"), "research", "Research", ""), FolderId: null);

        // Act
        var rejection = decision.ToUploadRejection();

        // Assert
        await Assert.That(rejection).IsNull();
    }

    [Test]
    [EpicRequirement("index-upload")]
    [MethodDataSource(nameof(Refusals))]
    public async Task ToUploadRejection_RefusedStaging_IsTheRejectionOfItsRule(DocumentRefusal reason, UploadRejection expected)
    {
        // Arrange
        DocumentStaging staging = new DocumentStaging.Refused(reason);

        // Act
        var rejection = staging.ToUploadRejection();

        // Assert
        await Assert.That(rejection).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ToUploadRejection_StagingAlreadyThere_IsAnIdentityCollision()
    {
        // Arrange
        DocumentStaging staging = new DocumentStaging.AlreadyThere(Document);

        // Act
        var rejection = staging.ToUploadRejection();

        // Assert
        await Assert.That(rejection).IsEqualTo(new UploadRejection.IdentityCollision());
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ToUploadRejection_StagedDocument_IsNull()
    {
        // Arrange
        DocumentStaging staging = new DocumentStaging.Staged(Document);

        // Act
        var rejection = staging.ToUploadRejection();

        // Assert
        await Assert.That(rejection).IsNull();
    }
}
