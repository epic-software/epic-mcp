using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Pairing;
using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Writes what a publish would do as the one block of JSON text that a model reads.
/// </summary>
/// <remarks>
/// <para>
/// The text holds the address, one line that counts what would be sent and left, the plan that a publish takes, the
/// next step, and then the things themselves, each left one with the reason. The plan is absent when nothing would be
/// sent, so a model cannot publish nothing.
/// </para>
/// <para>
/// A client can cut a long result off at its end. So the plan comes before the lists, and each list names at most
/// <see cref="MaxThings"/> things and counts the rest.
/// </para>
/// <para>
/// The title and the description of an index and of a document go to the host with it, and everyone there reads them.
/// So a thing that would be sent shows them, a long description by its start.
/// </para>
/// <para>
/// The text is not placed in HTML, so only what JSON demands is escaped, as in a receipt.
/// </para>
/// </remarks>
internal static class PublishPreviewText
{
    /// <summary>
    /// The most things that one list names.
    /// </summary>
    internal const int MaxThings = 100;

    /// <summary>
    /// The most characters of a description that the text shows.
    /// </summary>
    internal const int MaxDescription = 200;

    private const string WithPlan =
        "Show the person what would be sent, and call " + IndexPublishTools.PublishName + " with this plan only when they ask for it.";

    private const string NothingLeft = "Nothing would be sent: the host holds what this PC holds here.";

    private const string OnlyLeft = "Nothing would be sent. Each thing that would be left says why.";

    /// <summary>
    /// Writes the preview of a plan.
    /// </summary>
    /// <param name="plan">The plan, as the pairing computed it.</param>
    /// <returns>One compact JSON object.</returns>
    internal static string Write(PublishPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        bool sends = plan.WouldSend.Count > 0;
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("dataNotice", IndexPublishTools.DataNotice);
            writer.WriteString("address", new TransferTarget(plan.Index, plan.DossierId).Address);
            writer.WriteString("difference", Difference(plan));
            if (sends)
            {
                writer.WriteString("plan", plan.ToText());
            }

            writer.WriteString("next", sends ? WithPlan : plan.WouldLeave.Count > 0 ? OnlyLeft : NothingLeft);
            WriteSteps(writer, "wouldSend", "moreToSend", plan, plan.WouldSend);
            WriteSteps(writer, "wouldLeave", "moreToLeave", plan, plan.WouldLeave);
            writer.WriteEndObject();
            writer.Flush();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    // One line such as "Would send 1 folder and 2 documents. Would leave 1 dossier."
    private static string Difference(PublishPlan plan)
    {
        string send = TransferWords.Count(plan.WouldSend);
        string leave = TransferWords.Count(plan.WouldLeave);
        string line = send.Length == 0 ? "Would send nothing." : $"Would send {send}.";
        return leave.Length == 0 ? line : $"{line} Would leave {leave}.";
    }

    // Each thing with its kind, the name a person calls it, the folder of a document, what is sent along with it, its
    // address unless it is a folder, the revisions of a dossier and the reason of a thing that would be left.
    private static void WriteSteps(Utf8JsonWriter writer, string name, string rest, PublishPlan plan, IReadOnlyList<TransferStep> steps)
    {
        writer.WriteStartArray(name);
        foreach (TransferStep step in steps.Take(MaxThings))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", TransferWords.NameOf(step.Kind));
            writer.WriteString("name", step.Name);
            WriteOptional(writer, "folder", step.Folder);
            if (step.Fate != TransferFate.Left && plan.DetailsOf(step) is { } details)
            {
                // The title of an index is its name here already.
                WriteOptional(writer, "title", step.Kind == PairedKind.Document ? details.Title : null);
                WriteOptional(writer, "description", Start(details.Description));
            }

            WriteOptional(writer, "address", TransferReceipts.AddressOf(plan.Index, step));
            WriteOptional(writer, "previousRevision", step.PreviousRevision?.ToString("D"));
            WriteOptional(writer, "revision", step.Revision?.ToString("D"));
            WriteOptional(writer, "reason", step.Reason);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        if (steps.Count > MaxThings)
        {
            writer.WriteNumber(rest, steps.Count - MaxThings);
        }
    }

    // The start of a description in one line, or null for none. It is not cut in the middle of a surrogate pair.
    private static string? Start(string description)
    {
        string line = string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= MaxDescription)
        {
            return line;
        }

        int end = char.IsHighSurrogate(line[MaxDescription - 1]) ? MaxDescription - 1 : MaxDescription;
        return line[..end] + "…";
    }

    private static void WriteOptional(Utf8JsonWriter writer, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            writer.WriteString(name, value);
        }
    }
}
