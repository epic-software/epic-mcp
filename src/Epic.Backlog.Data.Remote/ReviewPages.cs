using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;

namespace Epic.Backlog.Data.Remote;

/// <summary>
/// Reassembles the C# review only after the selected snapshot has arrived in full.
/// </summary>
internal sealed class ReviewPages(BacklogView first)
{
    private readonly List<RequirementDetail> _requirements = [];
    private readonly List<Baseline> _history = [];
    private readonly List<Baseline> _current = [];
    private readonly ArrayBufferWriter<byte> _parts = new();
    private BacklogView? _summary;
    private BacklogFragment? _previous;

    /// <summary>
    /// Verifies the selected identity, the requested position and the exact progress advertised by the cursor.
    /// </summary>
    internal static bool Matches(BacklogView view, Guid workspace, Guid selected, string? cursor)
    {
        if (view.WorkspaceId != workspace || view.BacklogId != selected || string.IsNullOrWhiteSpace(view.Version)
            || view.Plan.Revision < 0 || !Valid(view.Plan.Items) || !Valid(view.Plan.Milestones) || !Valid(view.Plan.Gates)
            || !Valid(view.Plan.Tests) || !Valid(view.Plan.Evidence) || !Valid(view.Plan.Scenarios) || !Valid(view.Plan.Baselines)
            || !Valid(view.Plan.Decisions) || !Valid(view.Requirements) || !Valid(view.Readiness) || !Valid(view.Progress)
            || !Valid(view.Scenarios) || !Valid(view.CurrentScope) || !Valid(view.Backlogs))
        {
            return false;
        }

        if (view.Page is not { } page)
        {
            return cursor is null && HasSelection(view);
        }

        int position = page.Fragment?.Offset ?? 0;
        if (string.IsNullOrEmpty(page.Snapshot) || page.Snapshot.Length > 84 || page.Offset < 0 || page.Offset >= page.Total
            || position < 0 || cursor != Cursor(page.Snapshot, page.Offset, position))
        {
            return false;
        }

        if ((page.Offset != 0 || page.Fragment is not null) && HasEditingData(view))
        {
            return false;
        }

        long next = page.Offset;
        long nextByte = 0;
        int details = view.Requirements.Length + view.Plan.Baselines.Length + view.CurrentScope.Length;
        if (page.Fragment is { } fragment)
        {
            if (details != 0 || view.Backlogs.Length != 0 || fragment.Section is not ("edit" or "requirements" or "baselines" or "currentScope")
                || (fragment.Section == "edit") != (page.Offset == 0) || string.IsNullOrEmpty(fragment.Base64)
                || fragment.Base64.Length % 4 != 0)
            {
                return false;
            }

            nextByte = position + (long)fragment.Base64.Length / 4 * 3 - (fragment.Base64.Length - fragment.Base64.TrimEnd('=').Length);
            if (nextByte <= position || nextByte > fragment.Length)
            {
                return false;
            }

            if (nextByte == fragment.Length)
            {
                next++;
                nextByte = 0;
            }
        }
        else
        {
            if (page.Offset == 0 ? !HasSelection(view) : view.Backlogs.Length != 0 || details == 0)
            {
                return false;
            }

            next += details + (page.Offset == 0 ? 1 : 0);
        }

        return next <= page.Total && page.Next == (next == page.Total ? null : Cursor(page.Snapshot, next, nextByte));
    }

    /// <summary>
    /// Retains only consecutive records from the same review and decodes each large record once.
    /// </summary>
    internal void Add(BacklogView view)
    {
        if (view.Page is not { } page || page.Snapshot != first.Page!.Snapshot || page.Total != first.Page.Total
            || view.Version != first.Version || view.Plan.Revision != first.Plan.Revision)
        {
            throw Invalid();
        }

        if (page.Fragment is { } fragment)
        {
            if (_previous is not null && (_previous.Section != fragment.Section || _previous.Length != fragment.Length))
            {
                throw Invalid();
            }

            try
            {
                byte[] part = Convert.FromBase64String(fragment.Base64);
                if (fragment.Offset != _parts.WrittenCount || part.Length == 0)
                {
                    throw Invalid();
                }

                _parts.Write(part);
                _previous = fragment;
                if (fragment.Offset + part.Length == fragment.Length)
                {
                    ReadOnlySpan<byte> json = _parts.WrittenSpan;
                    switch (fragment.Section)
                    {
                        case "edit":
                            _summary = Decode<BacklogView>(json);
                            if (!Matches(_summary, first.WorkspaceId, first.BacklogId, null) || _summary.Page is not null
                                || _summary.Version != first.Version || _summary.Plan.Revision != first.Plan.Revision
                                || _summary.Requirements.Length != 0 || _summary.Plan.Baselines.Length != 0 || _summary.CurrentScope.Length != 0)
                            {
                                throw Invalid();
                            }

                            break;
                        case "requirements": _requirements.Add(Decode<RequirementDetail>(json)); break;
                        case "baselines": _history.Add(Decode<Baseline>(json)); break;
                        case "currentScope": _current.Add(Decode<Baseline>(json)); break;
                        default: throw Invalid();
                    }

                    _parts.Clear();
                    _previous = null;
                }
            }
            catch (Exception error) when (error is JsonException or FormatException)
            {
                throw Invalid();
            }

            return;
        }

        if (_previous is not null)
        {
            throw Invalid();
        }

        _summary ??= view;
        _requirements.AddRange(view.Requirements);
        _history.AddRange(view.Plan.Baselines);
        _current.AddRange(view.CurrentScope);
    }

    /// <summary>
    /// Returns a complete view after the last page, keeping the version that the host issued for edits.
    /// </summary>
    internal BacklogView Complete()
    {
        if (_previous is not null || _summary is null || 1 + _requirements.Count + _history.Count + _current.Count != first.Page!.Total)
        {
            throw Invalid();
        }

        return _summary with
        {
            Page = null,
            Requirements = [.. _requirements],
            Plan = _summary.Plan with { Baselines = [.. _history] },
            CurrentScope = [.. _current]
        };
    }

    private static string? Cursor(string snapshot, long index, long offset) =>
        index == 0 && offset == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{snapshot}.{index}.{offset}");

    private static T Decode<T>(ReadOnlySpan<byte> json) where T : class =>
        JsonSerializer.Deserialize<T>(json, RemoteBacklog.Json) ?? throw Invalid();

    private static bool Valid<T>(T[] items) => Array.TrueForAll(items, item => item is not null);

    private static bool HasEditingData(BacklogView view) =>
        view.Backlogs.Length != 0 || view.Scenarios.Length != 0 || view.Readiness.Length != 0 || view.Progress.Length != 0
        || view.Plan.Milestones.Length != 0 || view.Plan.Gates.Length != 0 || view.Plan.Items.Length != 0
        || view.Plan.Tests.Length != 0 || view.Plan.Scenarios.Length != 0 || view.Plan.Evidence.Length != 0 || view.Plan.Decisions.Length != 0;

    private static bool HasSelection(BacklogView view) =>
        view.Backlogs.Any(b => b.Id == view.BacklogId)
        && view.Backlogs.All(b => b.Id != Guid.Empty && !string.IsNullOrWhiteSpace(b.Name))
        && view.Backlogs.DistinctBy(b => b.Id).Count() == view.Backlogs.Length;

    private static BacklogStorageException Invalid() => new("The connected backlog returned inconsistent pages. Refresh the plan.");
}
