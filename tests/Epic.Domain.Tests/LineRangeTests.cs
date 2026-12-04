using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Code;

namespace Epic.Domain.Tests;

[Property("Boundary", "Domain")]
public sealed class LineRangeTests
{
    private static Func<string, LineRange> Sut => text => new LineRange(text);

    [Test, Property("Requirement", "evidence-line-ranges")]
    [Arguments("42", 42, 42)]
    [Arguments("42-45", 42, 45)]
    [Arguments("7-7", 7, 7)]
    [Arguments("2147483647", int.MaxValue, int.MaxValue)]
    public async Task TryGetBounds_NumericConvention_ReturnsInclusiveOneBasedBounds(string authored, int start, int end)
    {
        // Arrange
        LineRange range = Sut(authored);

        // Act
        var actual = range.TryGetBounds(out int actualStart, out int actualEnd);

        // Assert
        await Assert.That(actual).IsTrue();

        await Assert.That((actualStart, actualEnd)).IsEqualTo((start, end));
        await Assert.That(range.Value).IsEqualTo(authored);
    }

    [Test, Property("Requirement", "evidence-line-ranges")]
    [Arguments("L42-L45")]
    [Arguments("45-42")]
    [Arguments("0")]
    [Arguments(" 42")]
    public async Task TryGetBounds_AnyOtherText_HasNoBoundsAndKeepsTheAuthoredText(string authored)
    {
        // Arrange
        LineRange range = Sut(authored);

        // Act
        var actual = range.TryGetBounds(out int start, out int end);

        // Assert
        await Assert.That(actual).IsFalse();

        await Assert.That((start, end)).IsEqualTo((0, 0));
        await Assert.That(range.Value).IsEqualTo(authored);
    }

    [Test, Property("Requirement", "evidence-line-ranges")]
    [Arguments(10, 10, true)]
    [Arguments(10, 12, true)]
    [Arguments(12, 12, true)]
    [Arguments(9, 10, false)]
    [Arguments(12, 13, false)]
    [Arguments(13, 13, false)]
    public async Task Covers_SpanInsideCapturedLines_FollowsTheFirstLineAndTheCapturedLineCount(int startLine, int endLine, bool covered)
    {
        // Arrange

        // Act
        // The authored end (99) is deliberately wrong: three captured lines starting at 10 end at 12.
        CodeExcerpt excerpt = Excerpt("10-99", "one\r\ntwo\nthree");

        // Assert
        await Assert.That(excerpt.LineCount).IsEqualTo(3);
        await Assert.That(excerpt.Covers(new RepositoryKey("repo"), "commit-1", "src/File.cs", startLine, endLine)).IsEqualTo(covered);
    }

    [Test, Property("Requirement", "evidence-line-ranges")]
    [Arguments("other", "commit-1", "src/File.cs")]
    [Arguments("repo", "commit-2", "src/File.cs")]
    [Arguments("repo", "commit-1", "src/file.cs")]
    public async Task Covers_AnotherRepositoryCommitOrPath_IsNotCovered(string repository, string commit, string path)
    {
        // Arrange
        CodeExcerpt excerpt = Excerpt("10-12", "one\ntwo\nthree");

        // Act
        var actual = excerpt.Covers(new RepositoryKey(repository), commit, path, 10, 10);

        // Assert
        await Assert.That(actual).IsFalse();
    }

    [Test, Property("Requirement", "evidence-line-ranges")]
    [Arguments(null)]
    [Arguments("L10-L12")]
    public async Task Covers_RangeWithoutNumericBounds_IsNeverCovered(string? authored)
    {
        // Arrange
        CodeExcerpt excerpt = Excerpt(authored, "one\ntwo\nthree");

        // Act
        var actual = excerpt.Covers(new RepositoryKey("repo"), "commit-1", "src/File.cs", 1, 1);

        // Assert
        await Assert.That(actual).IsFalse();
    }

    private static CodeExcerpt Excerpt(string? lines, string text) =>
        new(new CodeReference(new RepositoryKey("repo"), "commit-1", "src/File.cs", lines is null ? null : new LineRange(lines)), text, "E1");
}
