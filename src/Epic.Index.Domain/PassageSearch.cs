namespace Epic.Index.Domain;

/// <summary>
/// Looks for a passage in a text, character for character, in a time that grows with the length of the text alone.
/// </summary>
/// <remarks>
/// The search of the runtime compares the whole passage at every place where it might start. A text that repeats itself
/// and a passage that differs from it only near its end then cost the product of both lengths, and nothing can stop the
/// search. This one looks for the start of the passage, and once the comparisons have cost as much as reading the text
/// it goes on without ever reading a character of the text twice.
/// </remarks>
internal static class PassageSearch
{
    // The part of the passage that is looked for first, and how much text is searched between two looks at the token.
    private const int StartLength = 8;
    private const int Stretch = 1 << 20;

    /// <summary>
    /// Tells whether the text holds the passage, as an ordinal comparison finds it.
    /// </summary>
    /// <param name="text">The text to search.</param>
    /// <param name="passage">The passage to find.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>True when the passage occurs in the text.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    internal static bool Holds(ReadOnlySpan<char> text, ReadOnlySpan<char> passage, CancellationToken cancellationToken)
    {
        ReadOnlySpan<char> start = passage[..Math.Min(StartLength, passage.Length)];
        long compared = 0;
        for (var position = 0; position <= text.Length - passage.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (compared > text.Length)
            {
                return HoldsInOnePass(text[position..], passage, cancellationToken);
            }

            ReadOnlySpan<char> stretch = text.Slice(position, Math.Min(Stretch + start.Length, text.Length - position));
            int offset = stretch.IndexOf(start);
            if (offset < 0)
            {
                position += stretch.Length - start.Length + 1;
                continue;
            }

            position += offset;
            int same = text[position..].CommonPrefixLength(passage);
            if (same == passage.Length)
            {
                return true;
            }

            compared += same;
            position++;
        }

        return false;
    }

    // Knuth, Morris and Pratt: after a difference, the passage says how much of it still matches.
    private static bool HoldsInOnePass(ReadOnlySpan<char> text, ReadOnlySpan<char> passage, CancellationToken cancellationToken)
    {
        var shorter = new int[passage.Length];
        for (int index = 1, matched = 0; index < passage.Length; index++)
        {
            LookAt(index);
            matched = Extend(passage, passage[index], matched);
            shorter[index] = matched;
        }

        for (int index = 0, matched = 0; index < text.Length; index++)
        {
            LookAt(index);
            matched = Extend(passage, text[index], matched);
            if (matched == passage.Length)
            {
                return true;
            }
        }

        return false;

        int Extend(ReadOnlySpan<char> passage, char next, int matched)
        {
            while (matched > 0 && passage[matched] != next)
            {
                matched = shorter[matched - 1];
            }

            return passage[matched] == next ? matched + 1 : matched;
        }

        void LookAt(int index)
        {
            if (index % Stretch == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }
}
