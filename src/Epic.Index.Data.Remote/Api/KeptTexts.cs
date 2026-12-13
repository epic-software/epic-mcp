namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Keeps texts that a host gave with an entity tag, so that the next read of one can ask whether it changed in place
/// of receiving it again.
/// </summary>
/// <remarks>
/// <para>The texts live in the memory of this process and nowhere else: connected mode keeps no copy of the Index
/// data on the PC. A kept text is never given out by itself. It is given out only after the host answered a request
/// of the signed-in person for that path with 304, so the host decides at every read who may read what.</para>
/// <para>The texts together stay within a bound. When a new text does not fit, the texts that were used longest ago
/// leave first. A text that is larger than the bound is not kept.</para>
/// </remarks>
/// <param name="maximumBytes">The most memory the kept texts take together, in bytes.</param>
internal sealed class KeptTexts(long maximumBytes)
{
    // A tag is sent back in a header. A host that gives a longer one is asked for the whole text every time.
    private const int MaximumEntityTagLength = 256;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, LinkedListNode<KeptText>> _byPath = new(StringComparer.Ordinal);

    // The text that was used last is first.
    private readonly LinkedList<KeptText> _byUse = new();
    private long _bytes;

    /// <summary>
    /// Gets the memory that the kept texts take together, in bytes.
    /// </summary>
    internal long Bytes
    {
        get
        {
            lock (_gate)
            {
                return _bytes;
            }
        }
    }

    /// <summary>
    /// Finds the text that is kept for a path and marks it as used now.
    /// </summary>
    /// <param name="path">The path the text was read from.</param>
    /// <returns>The kept text with its tag, or <see langword="null"/> when none is kept for the path.</returns>
    internal KeptText? Find(string path)
    {
        lock (_gate)
        {
            if (!_byPath.TryGetValue(path, out LinkedListNode<KeptText>? node))
            {
                return null;
            }

            _byUse.Remove(node);
            _byUse.AddFirst(node);
            return node.Value;
        }
    }

    /// <summary>
    /// Keeps the text that the host gave for a path, in place of an earlier one for that path.
    /// </summary>
    /// <param name="path">The path the text was read from.</param>
    /// <param name="entityTag">The strong entity tag the host gave the text, or <see langword="null"/> when it gave none.</param>
    /// <param name="text">The text.</param>
    /// <remarks>
    /// Without a tag nothing is kept, and what was kept for the path is dropped: the host no longer says which text it
    /// is.
    /// </remarks>
    internal void Keep(string path, string? entityTag, string text)
    {
        lock (_gate)
        {
            if (_byPath.Remove(path, out LinkedListNode<KeptText>? earlier))
            {
                _byUse.Remove(earlier);
                _bytes -= earlier.Value.Bytes;
            }

            if (entityTag is not { Length: > 0 and <= MaximumEntityTagLength })
            {
                return;
            }

            var kept = new KeptText(path, entityTag, text);
            if (kept.Bytes > maximumBytes)
            {
                return;
            }

            while (_bytes + kept.Bytes > maximumBytes && _byUse.Last is { } oldest)
            {
                _byUse.RemoveLast();
                _byPath.Remove(oldest.Value.Path);
                _bytes -= oldest.Value.Bytes;
            }

            _byPath[path] = _byUse.AddFirst(kept);
            _bytes += kept.Bytes;
        }
    }
}
