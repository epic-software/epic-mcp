using System.Globalization;
using System.Text;
using Epic.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Writes the one question that the person answers before a publish sends anything.
/// </summary>
/// <remarks>
/// <para>
/// The question is built from the plan and from nothing else. On the protocol revision that answers with an
/// input-required result, the tool runs a second time with the answer and must ask the same text again, or the answer
/// is not taken. A plan that still has its digest gives the same text.
/// </para>
/// <para>
/// The question names what would be sent, by count and by name, and says who reads it afterwards. Its length is
/// bounded: at most <see cref="MaxNames"/> names of each kind, each cut to
/// <see cref="TransferWords.MaxNameLength"/> characters, so it stays under 2,000 characters whatever the index holds.
/// </para>
/// </remarks>
internal static class PublishQuestion
{
    /// <summary>
    /// The most names of one kind that the question spells out. The rest is counted.
    /// </summary>
    internal const int MaxNames = 5;

    /// <summary>
    /// What the question says about who reads what is sent.
    /// </summary>
    internal const string Readers = "Everyone who signs in to the host can read what is sent.";

    /// <summary>
    /// What the question says about the titles and the descriptions that go along.
    /// </summary>
    internal const string Along = "Their titles and descriptions are sent with them.";

    /// <summary>
    /// Writes the question for a plan.
    /// </summary>
    /// <param name="plan">The plan that a publish would run, computed in this call.</param>
    /// <returns>The question as the person reads it.</returns>
    internal static string Of(PublishPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var question = new StringBuilder("Publish ");
        question.Append(TransferWords.Count(plan.WouldSend)).Append(" from the index ").Append(IndexName(plan)).Append(" to the host?");
        foreach (PairedKind kind in TransferWords.Kinds)
        {
            AppendNames(question, kind, NamesOf([.. plan.WouldSend.Where(step => step.Kind == kind)]));
        }

        var sent = plan.WouldSend.Select(step => (step.Kind, step.Id)).ToHashSet();
        if (plan.Comparison.Things.Any(thing => sent.Contains((thing.Kind, thing.Id)) && GoesWithMoreThanItsName(thing)))
        {
            question.Append(' ').Append(Along);
        }

        if (plan.Comparison.Things.Any(thing => thing is { Kind: PairedKind.Dossier, State: PairedState.ChangedInBoth }
            && sent.Contains((thing.Kind, thing.Id))))
        {
            question.Append(" The local version of a dossier that changed in both places becomes its newest revision on the host.");
        }

        if (plan.WouldLeave.Count > 0)
        {
            question.Append(" Not sent: ").Append(TransferWords.Count(plan.WouldLeave)).Append('.');
        }

        return question.Append(' ').Append(Readers).ToString();
    }

    // A sent index or document that only this PC holds brings its title and description.
    private static bool GoesWithMoreThanItsName(PairedThing thing) =>
        thing is { State: PairedState.OnlyLocal, Details: { } details } && (details.Title is not null || details.Description.Length > 0);

    // The names of things of one kind. Two documents can have one filename and two dossiers one title, and the person has to
    // tell them apart: such a document gets its folder behind its name, and such a dossier its ID.
    private static string[] NamesOf(TransferStep[] steps)
    {
        var shared = steps.GroupBy(step => step.Name, StringComparer.OrdinalIgnoreCase).Where(named => named.Count() > 1).Select(named => named.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. steps.Select(step =>
        {
            string name = TransferWords.OneLine(step.Name);
            string? apart = !shared.Contains(step.Name) ? null : step.Kind == PairedKind.Dossier ? step.Id : step.Folder;
            return string.IsNullOrEmpty(apart) ? name : $"{name} ({TransferWords.OneLine(apart)})";
        })];
    }

    // The index as a person knows it: its title, when the comparison holds it, and its short key.
    private static string IndexName(PublishPlan plan)
    {
        string key = TransferWords.OneLine(plan.Index.ShortKey);
        string? title = plan.Comparison.Things.FirstOrDefault(thing => thing.Kind == PairedKind.Index)?.Name;
        return string.IsNullOrWhiteSpace(title) ? key : $"\"{TransferWords.OneLine(title)}\" ({key})";
    }

    // One sentence for a kind, such as "Documents: a.md, b.md and 3 more."
    private static void AppendNames(StringBuilder question, PairedKind kind, string[] names)
    {
        if (names.Length == 0)
        {
            return;
        }

        string label = TransferWords.NameOf(kind, several: names.Length > 1);
        question.Append(' ').Append(char.ToUpperInvariant(label[0])).Append(label, 1, label.Length - 1).Append(": ")
            .AppendJoin(", ", names.Take(MaxNames));
        if (names.Length > MaxNames)
        {
            question.Append(" and ").Append((names.Length - MaxNames).ToString(CultureInfo.InvariantCulture)).Append(" more");
        }

        question.Append('.');
    }
}
