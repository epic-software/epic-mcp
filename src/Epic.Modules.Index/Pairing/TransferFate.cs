namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Names what a fetch or a publish did with one thing.
/// </summary>
internal enum TransferFate
{
    /// <summary>
    /// This run stored it in the place it was going to.
    /// </summary>
    Done,

    /// <summary>
    /// The place it was going to already held it, so nothing was stored twice.
    /// </summary>
    AlreadyThere,

    /// <summary>
    /// It was left as it is. The step says why.
    /// </summary>
    Left,

    /// <summary>
    /// It was sent and the answer was lost, so it may or may not be stored. The step says how to find out. It is not
    /// left as it is, and it is not counted so.
    /// </summary>
    Unconfirmed
}
