using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Code;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Boundary", "Domain")]
public sealed class LineRangeTests
{
    [Theory, Trait("Requirement", "evidence-line-ranges")]
    [InlineData("42", 42, 42)]
    [InlineData("42-45", 42, 45)]
    [InlineData("7-7", 7, 7)]
    [InlineData("2147483647", int.MaxValue, int.MaxValue)]
    public void TryGetBounds_NumericConvention_ReturnsInclusiveOneBasedBounds(string authored, int start, int end)
    {
        var range = new LineRange(authored);

        Assert.True(range.TryGetBounds(out int actualStart, out int actualEnd));

        Assert.Equal((start, end), (actualStart, actualEnd));
        Assert.Equal(authored, range.Value);
    }

    [Theory, Trait("Requirement", "evidence-line-ranges")]
    [InlineData("L42-L45")]
    [InlineData("45-42")]
    [InlineData("0")]
    [InlineData("007")]
    [InlineData("-3")]
    [InlineData("3-")]
    [InlineData("3-4-5")]
    [InlineData(" 42")]
    [InlineData("42 ")]
    [InlineData("42\n")]
    [InlineData("4 2")]
    [InlineData("+42")]
    [InlineData("999999999999999999")]
    [InlineData("1-999999999999999999")]
    [InlineData("٤٢")]
    public void TryGetBounds_AnyOtherText_HasNoBoundsAndKeepsTheAuthoredText(string authored)
    {
        var range = new LineRange(authored);

        Assert.False(range.TryGetBounds(out int start, out int end));

        Assert.Equal((0, 0), (start, end));
        Assert.Equal(authored, range.Value);
    }

    [Theory, Trait("Requirement", "evidence-line-ranges")]
    [InlineData(10, 10, true)]
    [InlineData(10, 12, true)]
    [InlineData(12, 12, true)]
    [InlineData(9, 10, false)]
    [InlineData(12, 13, false)]
    [InlineData(13, 13, false)]
    public void Covers_SpanInsideCapturedLines_FollowsTheFirstLineAndTheCapturedLineCount(int startLine, int endLine, bool covered)
    {
        // The authored end (99) is deliberately wrong: three captured lines starting at 10 end at 12.
        CodeExcerpt excerpt = Excerpt("10-99", "one\r\ntwo\nthree");

        Assert.Equal(3, excerpt.LineCount);
        Assert.Equal(covered, excerpt.Covers(new RepositoryKey("repo"), "commit-1", "src/File.cs", startLine, endLine));
    }

    [Theory, Trait("Requirement", "evidence-line-ranges")]
    [InlineData("other", "commit-1", "src/File.cs")]
    [InlineData("repo", "commit-2", "src/File.cs")]
    [InlineData("repo", "commit-1", "src/file.cs")]
    public void Covers_AnotherRepositoryCommitOrPath_IsNotCovered(string repository, string commit, string path)
    {
        CodeExcerpt excerpt = Excerpt("10-12", "one\ntwo\nthree");

        Assert.False(excerpt.Covers(new RepositoryKey(repository), commit, path, 10, 10));
    }

    [Theory, Trait("Requirement", "evidence-line-ranges")]
    [InlineData(null)]
    [InlineData("L10-L12")]
    public void Covers_RangeWithoutNumericBounds_IsNeverCovered(string? authored)
    {
        CodeExcerpt excerpt = Excerpt(authored, "one\ntwo\nthree");

        Assert.False(excerpt.Covers(new RepositoryKey("repo"), "commit-1", "src/File.cs", 1, 1));
    }

    private static CodeExcerpt Excerpt(string? lines, string text) =>
        new(new CodeReference(new RepositoryKey("repo"), "commit-1", "src/File.cs", lines is null ? null : new LineRange(lines)), text, "E1");
}
