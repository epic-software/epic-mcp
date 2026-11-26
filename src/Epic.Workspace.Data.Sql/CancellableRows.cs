namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Streams query results without reading another row after cancellation.
/// </summary>
internal static class CancellableRows
{
    /// <summary>Checks cancellation before moving to the next row and before returning it to the caller.</summary>
    internal static IEnumerable<T> Read<T>(IEnumerable<T> query, CancellationToken cancellationToken)
    {
        using IEnumerator<T> reader = query.GetEnumerator();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!reader.MoveNext())
            {
                yield break;
            }

            cancellationToken.ThrowIfCancellationRequested();
            yield return reader.Current;
        }
    }
}
