using System.Text.Json;
using Epic.Requests;

namespace Epic.UnitTests.KeptReceipts;

/// <summary>
/// Verifies that a kept receipt that cannot be read fails in the one way that every store reports as invalid data.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "request-pipeline")]
public sealed class RequestMadeReadTests
{
    /// <summary>
    /// Optional text is omitted on write. A value of any other type signals damage.
    /// </summary>
    [Test]
    [Arguments("name", "[]")]
    [Arguments("previousRevision", "42")]
    [Arguments("revision", "false")]
    [Arguments("reason", "null")]
    public async Task Read_NonTextEffectMember_FailsAsInvalidJson(string member, string value)
    {
        string kept = $$"""{"effects":[{"kind":"revised","address":"epic://notes/1","{{member}}":{{value}}}],"difference":"x"}""";

        await Assert.That(() => RequestMade.Read(kept)).ThrowsExactly<JsonException>();
    }

    /// <summary>
    /// A string that holds half of a surrogate pair as an escape is valid JSON and no text. Wherever it stands in a
    /// kept receipt, the read fails as invalid JSON does, and the failure of the decoder is its cause.
    /// </summary>
    /// <param name="kept">The kept receipt.</param>
    [Test]
    [Arguments("""{"effects":[{"kind":"created","address":"epic://notes/1"}],"difference":"One note \ud800 added."}""")]
    [Arguments("""{"effects":[{"kind":"created","address":"epic://notes/1"}],"difference":"\udc00"}""")]
    [Arguments("""{"effects":[{"kind":"created","address":"epic://notes/1"}],"difference":"\ud800A"}""")]
    [Arguments("""{"effects":[{"kind":"\ud800","address":"epic://notes/1"}],"difference":"x"}""")]
    [Arguments("""{"effects":[{"kind":"created","address":"epic://notes/\ud800"}],"difference":"x"}""")]
    [Arguments("""{"effects":[{"kind":"revised","address":"epic://notes/1","previousRevision":"\ud800"}],"difference":"x"}""")]
    [Arguments("""{"effects":[{"kind":"revised","address":"epic://notes/1","revision":"\ud800"}],"difference":"x"}""")]
    [Arguments("""{"effects":[{"kind":"left","address":"epic://notes/1","reason":"\ud800"}],"difference":"x"}""")]
    public async Task Read_AStringThatIsNotValidUnicode_FailsAsInvalidJson(string kept)
    {
        // Arrange

        // Act
        Action act = () => RequestMade.Read(kept);

        // Assert
        JsonException failure = (await Assert.That(act).ThrowsExactly<JsonException>())!;
        await Assert.That(failure.InnerException is InvalidOperationException).IsTrue();
    }

    /// <summary>
    /// The name of a member that holds half of a surrogate pair, and half of a pair that stands in the text itself,
    /// fail in the same way.
    /// </summary>
    /// <param name="kept">The kept receipt, with a question mark where half of a pair goes.</param>
    /// <param name="escaped">Whether the half of a pair is written as an escape.</param>
    [Test]
    [Arguments("""{"effects":[],"differ?":"x"}""", true)]
    [Arguments("""{"effects":[{"kind":"created","addr?":"epic://notes/1"}],"difference":"x"}""", true)]
    [Arguments("""{"effects":[],"difference":"?"}""", false)]
    public async Task Read_ANameOrATextThatIsNotValidUnicode_FailsAsInvalidJson(string kept, bool escaped)
    {
        // Arrange
        string damaged = kept.Replace("?", escaped ? "\\ud800" : "\ud800", StringComparison.Ordinal);

        // Act
        Action act = () => RequestMade.Read(damaged);

        // Assert
        await Assert.That(act).ThrowsExactly<JsonException>();
    }
}
