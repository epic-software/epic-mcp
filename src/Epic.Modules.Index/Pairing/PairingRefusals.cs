namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Names what a refusal of the pairing or of its tools is about, for a caller that acts on it.
/// </summary>
/// <remarks>
/// The view decides by these names whether it offers a retry or compares again, and never by the words of a message:
/// a message can come from a host. Local Epic alone sets a name. A refusal that a host sent has none.
/// </remarks>
internal static class PairingRefusals
{
    /// <summary>
    /// The installation is not connected to a host, so none of the operations can work on it.
    /// </summary>
    internal const string Connection = "connection";

    /// <summary>
    /// The plan no longer holds, because either place changed after it was computed. The caller compares again.
    /// </summary>
    internal const string Plan = "plan";
}
