using Epic.Index.Data.Remote.Api;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks the bound on the texts that connected mode keeps in memory: what leaves when a text does not fit, and what
/// is never kept.
/// </summary>
public sealed class KeptTextsTests
{
    // An entry of this path, this tag and a text of ten characters takes (2 + 3 + 10) * 2 = 30 bytes.
    private const string Tag = "\"v\"";
    private const string Text = "0123456789";
    private const int EntryBytes = 30;

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task Keep_TextThatDoesNotFit_DropsTheTextThatWasUsedLongestAgo()
    {
        // Arrange
        var texts = new KeptTexts(2 * EntryBytes);
        texts.Keep("/a", Tag, Text);
        texts.Keep("/b", Tag, Text);

        // Act
        texts.Keep("/c", Tag, Text);

        // Assert
        await Assert.That((texts.Find("/a") is null, texts.Find("/b") is null, texts.Find("/c") is null, texts.Bytes))
            .IsEqualTo((true, false, false, 2L * EntryBytes));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task Find_KeptText_CountsAsAUseSoAnotherTextLeavesFirst()
    {
        // Arrange
        var texts = new KeptTexts(2 * EntryBytes);
        texts.Keep("/a", Tag, Text);
        texts.Keep("/b", Tag, Text);
        texts.Find("/a");

        // Act
        texts.Keep("/c", Tag, Text);

        // Assert
        await Assert.That((texts.Find("/a") is null, texts.Find("/b") is null, texts.Find("/c") is null)).IsEqualTo((false, true, false));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task Keep_TextLargerThanTheBound_IsNotKeptAndDropsNothing()
    {
        // Arrange
        var texts = new KeptTexts(2 * EntryBytes);
        texts.Keep("/a", Tag, Text);

        // Act
        texts.Keep("/b", Tag, new string('x', 100));

        // Assert
        await Assert.That((texts.Find("/a") is null, texts.Find("/b") is null, texts.Bytes)).IsEqualTo((false, true, (long)EntryBytes));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(null)]
    [Arguments("")]
    public async Task Keep_WithoutATag_DropsWhatWasKeptForThePath(string? tag)
    {
        // Arrange
        var texts = new KeptTexts(2 * EntryBytes);
        texts.Keep("/a", Tag, Text);

        // Act
        texts.Keep("/a", tag, Text);

        // Assert
        await Assert.That((texts.Find("/a") is null, texts.Bytes)).IsEqualTo((true, 0L));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task Keep_TagLongerThanAHeaderShouldCarry_IsNotKept()
    {
        // Arrange
        var texts = new KeptTexts(long.MaxValue);

        // Act
        texts.Keep("/a", "\"" + new string('v', 255) + "\"", Text);

        // Assert
        await Assert.That(texts.Find("/a")).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task Keep_SamePathAgain_HoldsTheNewTextAndCountsItOnce()
    {
        // Arrange
        var texts = new KeptTexts(2 * EntryBytes);
        texts.Keep("/a", Tag, Text);

        // Act
        texts.Keep("/a", "\"w\"", "9876543210");

        // Assert
        await Assert.That((texts.Find("/a")?.EntityTag, texts.Find("/a")?.Text, texts.Bytes)).IsEqualTo(("\"w\"", "9876543210", (long)EntryBytes));
    }
}
