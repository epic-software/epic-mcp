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
    Left
}
