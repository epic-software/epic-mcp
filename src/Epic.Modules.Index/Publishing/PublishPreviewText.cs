using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Epic.Index;
using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Writes what a publish would do as the one block of JSON text that a model reads.
/// </summary>
/// <remarks>
/// <para>
/// The text holds the address, what would be sent, what would be left and why, one line that counts both, the plan
/// that a publish takes, and the next step. The plan is absent when nothing would be sent, so a model cannot publish
/// nothing.
/// </para>
/// <para>
/// The text is not placed in HTML, so only what JSON demands is escaped, as in a receipt.
/// </para>
/// </remarks>
internal static class PublishPreviewText
{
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
            writer.WriteString("address", new TransferTarget(plan.Index, plan.DossierId).Address);
            WriteSteps(writer, "wouldSend", plan.Index, plan.WouldSend);
            WriteSteps(writer, "wouldLeave", plan.Index, plan.WouldLeave);
            writer.WriteString("difference", Difference(plan));
            if (sends)
            {
                writer.WriteString("plan", plan.Text);
            }

            writer.WriteString("next", sends ? WithPlan : plan.WouldLeave.Count > 0 ? OnlyLeft : NothingLeft);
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

    // Each thing with its kind, the name a person calls it, its address unless it is a folder, the revisions of a
    // dossier and the reason of a thing that would be left.
    private static void WriteSteps(Utf8JsonWriter writer, string name, IndexDestination index, IReadOnlyList<TransferStep> steps)
    {
        writer.WriteStartArray(name);
        foreach (TransferStep step in steps)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", TransferWords.NameOf(step.Kind));
            writer.WriteString("name", step.Name);
            WriteOptional(writer, "address", TransferReceipts.AddressOf(index, step));
            WriteOptional(writer, "previousRevision", step.PreviousRevision?.ToString("D"));
            WriteOptional(writer, "revision", step.Revision?.ToString("D"));
            WriteOptional(writer, "reason", step.Reason);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteOptional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }
}
