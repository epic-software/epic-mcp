using System.Globalization;
using Epic.Index.Domain;

namespace Epic.Modules.Index.Paging;

/// <summary>
/// What a caller asks of one page of a list: how large the page may be and where it starts.
/// </summary>
/// <remarks>
/// These are the two parameters of the list operations of the Index API. They are read here, so every host over the
/// Index operations admits and refuses the same values.
/// </remarks>
public sealed record IndexPageRequest
{
    /// <summary>
    /// The name of the parameter that holds the largest body the caller wants for the page.
    /// </summary>
    public const string MaxBytesName = "maxBytes";

    /// <summary>
    /// The name of the parameter that holds the cursor of the page before.
    /// </summary>
    public const string AfterName = "after";

    /// <summary>
    /// The largest number of characters of a cursor.
    /// </summary>
    public const int MaximumCursorLength = 256;

    // The digits of the largest size, 2147483647.
    private const int MaximumDigits = 10;

    private IndexPageRequest(int maxBytes, string? after)
    {
        MaxBytes = maxBytes;
        After = after;
    }

    /// <summary>
    /// Gets the largest body the caller wants for the page, in bytes.
    /// </summary>
    public int MaxBytes { get; }

    /// <summary>
    /// Gets the cursor that the page before named, or <see langword="null"/> for the first page.
    /// </summary>
    public string? After { get; }

    /// <summary>
    /// Reads the two parameters of a request for a page.
    /// </summary>
    /// <param name="maxBytes">Every value the request holds for <see cref="MaxBytesName"/>.</param>
    /// <param name="after">Every value the request holds for <see cref="AfterName"/>.</param>
    /// <returns>The request.</returns>
    /// <exception cref="IndexRuleException">
    /// The size is missing, is given more than once or is not a whole number from 1 to 2147483647 in digits only, or
    /// the cursor is given more than once, is empty or is longer than <see cref="MaximumCursorLength"/> characters.
    /// </exception>
    public static IndexPageRequest Read(IReadOnlyList<string?> maxBytes, IReadOnlyList<string?> after)
    {
        ArgumentNullException.ThrowIfNull(maxBytes);
        ArgumentNullException.ThrowIfNull(after);
        if (maxBytes.Count == 0)
        {
            // A local Epic from before the lists were paged sends no size. It would show a first page as the whole list.
            throw new IndexRuleException(
                $"This host answers a list in pages and needs the parameter {MaxBytesName}. A local Epic that does not send it is too old for this host: update it.",
                MaxBytesName);
        }

        if (maxBytes is not [{ Length: >= 1 and <= MaximumDigits } size] || !size.All(char.IsAsciiDigit)
            || !int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out int bytes) || bytes < 1)
        {
            throw new IndexRuleException($"Send {MaxBytesName} once, as a whole number from 1 to {int.MaxValue} in digits only.", MaxBytesName);
        }

        return after switch
        {
            [] => new(bytes, null),
            [{ Length: >= 1 and <= MaximumCursorLength } cursor] => new(bytes, cursor),
            _ => throw new IndexRuleException(
                $"Send {AfterName} once, as the value of next in the page before, or leave it out for the first page.", AfterName)
        };
    }
}
