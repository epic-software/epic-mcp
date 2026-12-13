namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Answers, for one dossier whose newest revisions differ, whether each place also holds the newest revision of the
/// other.
/// </summary>
/// <remarks>
/// <para>
/// A place that holds the newest revision of the other as an earlier revision of its own is ahead. The answers are
/// asked of the storages before a comparison, so that the comparison itself reads nothing.
/// </para>
/// <para>
/// The host also holds a local revision when it took the content of it as the person's own version, under the ID that
/// <see cref="PublishPlanner.RevisionOfMine"/> derives. Such a publish may have stopped before this PC saved that
/// revision. The host is then ahead, and a fetch completes what the publish began. Without this the dossier would count
/// as changed in both places, and a repeat of the publish would store the same content on the host a second time.
/// </para>
/// </remarks>
/// <param name="ThisPcHoldsHostRevision">Whether this PC holds the newest revision of the host.</param>
/// <param name="HostHoldsLocalRevision">Whether the host holds the newest revision of this PC, under its own ID or under the derived one.</param>
internal sealed record HeldRevisions(bool ThisPcHoldsHostRevision, bool HostHoldsLocalRevision);
