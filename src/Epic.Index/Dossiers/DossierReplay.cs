namespace Epic.Index;

/// <summary>
/// Says what a revision identity that a request carries means for that request.
/// </summary>
public enum DossierReplay
{
    /// <summary>
    /// No revision of the workspace has the identity. The request is new.
    /// </summary>
    New,

    /// <summary>
    /// The dossier holds a revision under the identity that the same request saved. The request is answered with it.
    /// </summary>
    Repeat,

    /// <summary>
    /// Another request owns the identity.
    /// </summary>
    Conflict
}
