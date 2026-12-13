using Epic.Index.Domain;
using Epic.Modules.Index.Paging;
using Epic.Testing;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Checks which values of the two parameters of a request for a page are read, and that every other value is refused
/// as input the caller can correct.
/// </summary>
public sealed class IndexPageRequestTests
{
    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("1", 1)]
    [Arguments("4194304", 4194304)]
    [Arguments("2147483647", 2147483647)]
    [Arguments("0000000512", 512)]
    public async Task Read_WholeNumberInDigits_IsTheSizeOfTheFirstPage(string maxBytes, int expected)
    {
        // Act
        var request = IndexPageRequest.Read([maxBytes], []);

        // Assert
        await Assert.That((request.MaxBytes, request.After)).IsEqualTo((expected, null));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments(1)]
    [Arguments(256)]
    public async Task Read_CursorOfAnAllowedLength_IsWhereThePageStarts(int length)
    {
        // Arrange
        string cursor = new('c', length);

        // Act
        var request = IndexPageRequest.Read(["64"], [cursor]);

        // Assert
        await Assert.That((request.MaxBytes, request.After)).IsEqualTo((64, cursor));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Read_NoSizeAtAll_IsRefusedWithWordsForALocalEpicThatDoesNotAskForPages()
    {
        // Act
        Action act = () => IndexPageRequest.Read([], []);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Member).IsEqualTo("maxBytes");
        await Assert.That(refusal.Message).Contains("in pages").And.Contains("maxBytes").And.Contains("update");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("")]
    [Arguments("0")]
    [Arguments("00")]
    [Arguments("-1")]
    [Arguments("+1")]
    [Arguments("1.0")]
    [Arguments("1e3")]
    [Arguments(" 1")]
    [Arguments("1 ")]
    [Arguments("1\0")]
    [Arguments("0x10")]
    [Arguments("１")]
    [Arguments("٣")]
    [Arguments("2147483648")]
    [Arguments("00000000001")]
    [Arguments("99999999999999999999")]
    [Arguments(null)]
    public async Task Read_SizeThatIsNotAWholeNumberInDigitsWithinTheRange_IsRefused(string? maxBytes)
    {
        // Act
        Action act = () => IndexPageRequest.Read([maxBytes], []);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Member).IsEqualTo("maxBytes");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Read_SizeGivenTwice_IsRefused()
    {
        // Act
        Action act = () => IndexPageRequest.Read(["1", "1"], []);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Member).IsEqualTo("maxBytes");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments(0)]
    [Arguments(257)]
    public async Task Read_CursorThatIsEmptyOrTooLong_IsRefused(int length)
    {
        // Act
        Action act = () => IndexPageRequest.Read(["64"], [new string('c', length)]);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Member).IsEqualTo("after");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Read_CursorGivenTwice_IsRefused()
    {
        // Act
        Action act = () => IndexPageRequest.Read(["64"], ["c", "c"]);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Member).IsEqualTo("after");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Read_CursorWithoutAValue_IsRefused()
    {
        // Act
        Action act = () => IndexPageRequest.Read(["64"], [null]);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Member).IsEqualTo("after");
    }
}
