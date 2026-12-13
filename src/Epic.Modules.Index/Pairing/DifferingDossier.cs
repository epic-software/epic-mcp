namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Names a dossier that both places hold with different newest revisions.
/// </summary>
/// <param name="DossierId">The ID of the dossier.</param>
/// <param name="LocalRevision">Its newest revision on this PC.</param>
/// <param name="HostRevision">Its newest revision on the host.</param>
internal sealed record DifferingDossier(Guid DossierId, Guid LocalRevision, Guid HostRevision);
