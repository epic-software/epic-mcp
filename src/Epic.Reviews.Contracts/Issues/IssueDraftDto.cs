namespace Epic.Reviews.Contracts.Issues;

/// <summary>
/// Carries the exact title and text of an issue, as its author approved them.
/// </summary>
/// <remarks>
/// The text is provider markup and is sent as it is: nothing is trimmed, escaped or added. Length limits
/// belong to the provider, which reports them when the issue is created.
/// </remarks>
public sealed record IssueDraftDto
{
    /// <summary>
    /// Gets the title of the issue.
    /// </summary>
    /// <value>One line with visible text and no control characters.</value>
    public string Title { get; }

    /// <summary>
    /// Gets the text of the issue.
    /// </summary>
    /// <value>Text that is not empty or white space.</value>
    public string Body { get; }

    /// <summary>
    /// Rejects a draft without a usable title or text before authentication or network access.
    /// </summary>
    /// <param name="title">The title: one line, not blank.</param>
    /// <param name="body">The text: not blank.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="title"/> or <paramref name="body"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="title"/> or <paramref name="body"/> is empty or white space, or
    /// <paramref name="title"/> holds a line break or another control character.
    /// </exception>
    public IssueDraftDto(string title, string body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        if (title.Any(char.IsControl))
        {
            throw new ArgumentException("An issue title is one line without control characters.", nameof(title));
        }

        Title = title;
        Body = body;
    }
}
