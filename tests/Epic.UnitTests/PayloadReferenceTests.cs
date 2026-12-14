using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Pins that <see cref="PayloadReference.Verify"/> admits kept bytes only when they are the bytes of the upload, in
/// length and in digest.
/// </summary>
public sealed class PayloadReferenceTests
{
    private const string Content = "Exact\r\nbytes.\n";
    private const string ContentDigest = "92969CCDE309B909E76073DD211B0EFEF81CEA936C2E8B45B417C8ED57BF0214";
    private const string Mismatch = "The stored Markdown no longer matches its upload.";
    private static readonly Guid WorkspaceId = new("10000000-0000-0000-0000-000000000001");

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Verify_BytesOfTheUpload_ReturnsThem()
    {
        // Arrange
        PayloadReference reference = Reference(ContentDigest, 14);
        byte[] stored = System.Text.Encoding.UTF8.GetBytes(Content);

        // Act
        byte[] verified = reference.Verify(stored);

        // Assert
        await Assert.That(verified).IsSameReferenceAs(stored);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Verify_NoBytesKept_ThrowsStorageFailureThatTheyAreMissing()
    {
        // Arrange
        PayloadReference reference = Reference(ContentDigest, 14);

        // Act
        Func<byte[]> act = () => reference.Verify(null);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo("The stored Markdown payload is missing.");
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Verify_BytesOfAnotherLengthWithTheirOwnDigest_ThrowsStorageFailureThatTheyNoLongerMatch()
    {
        // Arrange
        PayloadReference reference = Reference(ContentDigest, 15);

        // Act
        Func<byte[]> act = () => reference.Verify(System.Text.Encoding.UTF8.GetBytes(Content));

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo(Mismatch);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Verify_BytesOfTheSameLengthWithAnotherDigest_ThrowsStorageFailureThatTheyNoLongerMatch()
    {
        // Arrange
        PayloadReference reference = Reference(ContentDigest, 14);

        // Act
        Func<byte[]> act = () => reference.Verify(System.Text.Encoding.UTF8.GetBytes("Exact\r\nbytes!\n"));

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo(Mismatch);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Verify_BytesOverTheLargestDocumentWithTheirOwnSizeAndDigest_ThrowsStorageFailureThatTheyNoLongerMatch()
    {
        // Arrange
        byte[] stored = new byte[MarkdownDocument.MaximumSize + 1];
        PayloadReference reference = Reference(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stored)), stored.Length);

        // Act
        Func<byte[]> act = () => reference.Verify(stored);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo(Mismatch);
    }

    private static PayloadReference Reference(string digest, long size) => new(WorkspaceId, "research", "7k3m9q2d", digest, size);
}
