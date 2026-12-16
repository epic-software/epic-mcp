using System.Globalization;
using Epic.Designer.Contracts;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Takes one page out of a list that a Designer service returned whole.
/// </summary>
/// <remarks>
/// <para>
/// The contract is the one the Index lists keep: a page holds at most <see cref="Limit"/> items, and the result names
/// the cursor of the page that follows in <c>next</c>, which is absent on the last page. A caller passes that cursor
/// back and never computes one. The cursor is the position of the first item of the next page, written as text.
/// </para>
/// <para>
/// The services answer a whole list today, so a page is cut out of the answer and no storage query changes. A list
/// that changes between two pages can repeat or skip an item, as any list read in pages can.
/// </para>
/// </remarks>
internal sealed class DesignerPage
{
    /// <summary>
    /// The number of items a page holds when the call names no limit.
    /// </summary>
    internal const int DefaultLimit = 50;

    /// <summary>
    /// The most items one page holds, whatever limit the call names.
    /// </summary>
    internal const int MaxLimit = 200;

    private const string BadCursor = "That cursor is not one a list returned. Pass the next of the previous page, or omit the cursor to read the first page.";

    private DesignerPage(int start, int limit)
    {
        Start = start;
        Limit = limit;
    }

    /// <summary>
    /// The position of the first item of the page.
    /// </summary>
    internal int Start { get; }

    /// <summary>
    /// The most items the page holds.
    /// </summary>
    internal int Limit { get; }

    /// <summary>
    /// Reads the page a call asks for.
    /// </summary>
    /// <param name="cursor">The cursor the caller passed, or <see langword="null"/> for the first page.</param>
    /// <param name="limit">
    /// The limit the caller passed. A value below 1 reads one item and a value above <see cref="MaxLimit"/> reads that
    /// many, so a call never fails on its bounds, as a text window does.
    /// </param>
    /// <returns>The page.</returns>
    /// <exception cref="DesignerValidationException">The cursor is not one that a page returned.</exception>
    internal static DesignerPage Read(string? cursor, int limit)
    {
        int start = 0;
        if (cursor is not null && (!int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out start)
            || !string.Equals(start.ToString(CultureInfo.InvariantCulture), cursor, StringComparison.Ordinal)))
        {
            throw new DesignerValidationException(BadCursor);
        }

        return new(start, Math.Clamp(limit, 1, MaxLimit));
    }

    /// <summary>
    /// Cuts this page out of the whole list.
    /// </summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="items">The whole list, in the order the service gave it.</param>
    /// <returns>The items of the page, and the cursor of the page that follows or <see langword="null"/> on the last page.</returns>
    internal (T[] Items, string? Next) Take<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        int start = Math.Min(Start, items.Count);
        int end = (int)Math.Min((long)start + Limit, items.Count);
        return ([.. items.Take(start..end)], end < items.Count ? end.ToString(CultureInfo.InvariantCulture) : null);
    }
}
