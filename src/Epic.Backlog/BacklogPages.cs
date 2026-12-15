using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;

namespace Epic.Backlog;

/// <summary>
/// Pages the editing summary, the ordered requirement catalogue and baseline details independently of the write model.
/// </summary>
internal static class BacklogPages
{
    // MCP sends both structured JSON and a quoted text copy over a 10 MiB line. Allow for escaping in that second copy.
    private const int PageBytes = 1024 * 1024;
    private const int FragmentBytes = PageBytes * 3 / 4;

    /// <summary>
    /// Projects whole records in order, splitting only a single record that exceeds the page budget.
    /// </summary>
    internal static BacklogView Project(BacklogView view, string? cursor, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        BacklogView summary = view with { Requirements = [], Plan = view.Plan with { Baselines = [] }, CurrentScope = [] };
        int total = checked(1 + view.Requirements.Length + view.Plan.Baselines.Length + view.CurrentScope.Length);
        (string? expected, int start, int position) = Parse(cursor);
        // A sibling rename changes the picker without invalidating the edit version. The UTC day also determines expiry.
        DateTimeOffset now = view.CurrentScope.FirstOrDefault()?.RecordedAt ?? DateTimeOffset.UnixEpoch;
        long ticks = now.UtcTicks;
        if (expected is not null && (!long.TryParse(expected.AsSpan(65), CultureInfo.InvariantCulture, out ticks)
            || ticks < 0 || ticks > DateTimeOffset.MaxValue.Ticks))
        {
            throw InvalidCursor();
        }

        string digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { view.Version, view.Backlogs, view.Scenarios, Day = now.UtcDateTime.Date, Total = total, Ticks = ticks }, JsonSerializerOptions.Web)));
        string snapshot = FormattableString.Invariant($"{digest}-{ticks}");
        if (expected is not null && expected != snapshot)
        {
            throw new BacklogConflictException("The selected review changed. Read the backlog again from the beginning.");
        }

        if (start >= total)
        {
            throw InvalidCursor();
        }

        // Record zero is the editable projection. Stable offsets allow any host to serve the next page without a cache.
        int index = start;
        int remaining = PageBytes;
        var empty = new BacklogView(view.WorkspaceId, view.Version, Plan.Empty with { Revision = view.Plan.Revision },
            [], [], [], [], [], view.BacklogId, []);
        BacklogView result = empty;
        BacklogFragment? fragment = null;
        int nextByte = 0;
        if (index == 0 && Fits(summary, "edit"))
        {
            result = summary;
        }

        int baselines = 1 + view.Requirements.Length;
        int live = baselines + view.Plan.Baselines.Length;
        RequirementDetail[] requirements = Take(view.Requirements, 1, "requirements");
        Baseline[] history = Take(view.Plan.Baselines, baselines, "baselines");
        // Current scope is captured on demand. Keep its timestamp identical when one record spans several responses.
        Baseline[] current = Take(view.CurrentScope, live, "currentScope",
            scope => scope with { RecordedAt = new DateTimeOffset(ticks, TimeSpan.Zero) });
        string? next = index == total ? null : FormattableString.Invariant($"{snapshot}.{index}.{nextByte}");
        return result with
        {
            Requirements = requirements,
            Plan = result.Plan with { Baselines = history },
            CurrentScope = current,
            Page = cursor is null && next is null ? null : new(snapshot, start, total, next, fragment)
        };

        T[] Take<T>(T[] rows, int first, string section, Func<T, T>? normalize = null)
        {
            if (index < first || index >= first + rows.Length || fragment is not null)
            {
                return [];
            }

            var page = new List<T>();
            while (index < first + rows.Length)
            {
                T row = rows[index - first];
                if (normalize is not null)
                {
                    row = normalize(row);
                }

                if (!Fits(row, section))
                {
                    break;
                }

                page.Add(row);
            }

            return [.. page];
        }

        bool Fits<T>(T row, string section)
        {
            token.ThrowIfCancellationRequested();
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(row, JsonSerializerOptions.Web);
            if (position != 0 && (json.Length <= PageBytes || position >= json.Length || position % FragmentBytes != 0))
            {
                throw InvalidCursor();
            }

            if (json.Length <= remaining)
            {
                remaining -= json.Length + 1;
                index++;
                return true;
            }

            if (index == start)
            {
                int count = Math.Min(FragmentBytes, json.Length - position);
                fragment = new(section, position, json.Length, Convert.ToBase64String(json, position, count));
                if (position + count == json.Length)
                {
                    index++;
                }
                else
                {
                    nextByte = position + count;
                }
            }

            return false;
        }
    }

    private static (string? Snapshot, int Index, int Position) Parse(string? cursor)
    {
        if (cursor is null)
        {
            return (null, 0, 0);
        }

        if (cursor.Length > 112 || cursor.Split('.') is not [string snapshot, string index, string position]
            || snapshot.Length is < 66 or > 84 || snapshot[64] != '-'
            || !int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out int start)
            || !int.TryParse(position, NumberStyles.None, CultureInfo.InvariantCulture, out int offset)
            || start == 0 && offset == 0)
        {
            throw InvalidCursor();
        }

        return (snapshot, start, offset);
    }

    private static PlanningException InvalidCursor() => new("Use the continuation returned by the previous backlog read.");
}
