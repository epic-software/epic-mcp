namespace Epic.Workspace.Contracts;

/// <summary>
/// Describes one automated run of a hosted repository, such as a run of a GitHub Actions workflow.
/// </summary>
/// <remarks>
/// <para>
/// An optional fact is null when the provider states none, and when it states one that is not usable: text in which no
/// character shows, such as empty text, white space, a zero-width space or nonspacing marks alone, text that is longer
/// than its bound, text with a control character, a bidirectional control character, a line or paragraph separator, a
/// tag character or an ignorable code point reserved beside the tag characters, text with a variation selector that
/// stands first or directly after another one, a number that is not positive, a branch that Git cannot hold, or a time
/// in another form than the one below. <see cref="Event"/>, <see cref="Actor"/>, <see cref="Status"/> and
/// <see cref="Conclusion"/> hold at most 100 UTF-16 units, every other text at most 1,024.
/// </para>
/// <para>
/// A time is read from an ISO 8601 date and time in the extended form, such as <c>2026-12-29T10:00:00Z</c>: an
/// upper-case <c>T</c>, seconds and a fraction of a second that can be absent, and then <c>Z</c> or an offset written
/// <c>±hh:mm</c> or <c>±hh</c>. A time without a zone, a date alone and the basic form without separators are null.
/// </para>
/// <para>
/// The text is that of the provider and of the people who wrote the workflow or opened the pull request, also from a
/// fork. Zero-width joiners and other format characters pass inside visible text, because emoji and several scripts need
/// them. Tag characters, U+E0000 to U+E007F, do not: a person does not see them and a program that reads the text does.
/// Text with an emoji flag built from them, such as the flag of Scotland, is therefore null too. One variation selector
/// after another character passes, as in an emoji. A run of them does not, because it can carry hidden text as well. A
/// caller treats the text as data and encodes it where it shows it.
/// </para>
/// </remarks>
/// <param name="Id">The provider's stable ID of the run. A new attempt keeps it.</param>
/// <param name="Attempt">The number of the latest attempt of the run, from 1.</param>
/// <param name="Commit">The full ID of the head commit the run is for, in lowercase.</param>
public sealed record HostedRun(long Id, long Attempt, string Commit)
{
    /// <summary>
    /// The number of the run within its workflow.
    /// </summary>
    public long? Number { get; init; }

    /// <summary>
    /// The name of the workflow.
    /// </summary>
    public string? WorkflowName { get; init; }

    /// <summary>
    /// The path of the workflow, such as <c>.github/workflows/build.yml</c>, as the provider states it. It can carry a
    /// reference after an at sign and need not name a file of the head commit.
    /// </summary>
    public string? WorkflowPath { get; init; }

    /// <summary>
    /// The title of the run, such as the first line of a commit message or the title of a pull request.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// The short name the provider states for the head of the run, such as <c>main</c>, and not a full reference.
    /// It can be the name of a tag, and for a pull request from a fork it is a branch of the fork. It is null for a
    /// name Git cannot hold.
    /// </summary>
    public string? Branch { get; init; }

    /// <summary>
    /// What started the run, for example <c>push</c>, <c>pull_request</c> or <c>schedule</c>. The provider can add values.
    /// </summary>
    public string? Event { get; init; }

    /// <summary>
    /// The login of who started the latest attempt, or of who started the run when the provider names nobody for the attempt.
    /// </summary>
    public string? Actor { get; init; }

    /// <summary>
    /// How far the run is, for example <c>queued</c>, <c>in_progress</c> or <c>completed</c>. The provider can add values.
    /// </summary>
    public string? Status { get; init; }

    /// <summary>
    /// How the run ended, for example <c>success</c>, <c>failure</c> or <c>cancelled</c>. Null while it has not ended.
    /// The provider can add values.
    /// </summary>
    public string? Conclusion { get; init; }

    /// <summary>
    /// When the run was created.
    /// </summary>
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>
    /// When the latest attempt started.
    /// </summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>
    /// When the provider last changed the run.
    /// </summary>
    public DateTimeOffset? UpdatedAt { get; init; }
}
