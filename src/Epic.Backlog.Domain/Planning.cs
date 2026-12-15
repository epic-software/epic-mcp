using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Epic.Backlog.Domain;

/// <summary>
/// Distinguishes an inadmissible plan from a stale edit.
/// </summary>
public sealed class PlanningException(string message) : Exception(message);

/// <summary>
/// A workspace can rename its plans without changing references to their history.
/// </summary>
public sealed record BacklogChoice(Guid Id, string Name)
{
    /// <summary>
    /// Reserve distinct names within the workspace so a picker can identify the intended destination.
    /// </summary>
    public static string ValidateName(string name, IEnumerable<BacklogChoice> existing, Guid? renaming)
    {
        string clean = Planning.Text(name.Trim(), "Backlog name", 100).Normalize();
        if (clean.Any(char.IsControl) || clean.Length > 100)
        {
            throw new PlanningException("Use a single line of up to 100 characters for the backlog name.");
        }

        if (existing.Any(b => b.Id != renaming && string.Equals(b.Name, clean, StringComparison.OrdinalIgnoreCase)))
        {
            throw new PlanningException("Choose a different backlog name in this workspace.");
        }

        return clean;
    }
}

/// <summary>
/// Places an outcome on the roadmap. Scope is defined by the gates attached to this identity.
/// </summary>
public sealed record Milestone(string Id, string Title, string? Due = null, string? Outcome = null, string? Owner = null,
    string[]? DependsOn = null);

/// <summary>
/// Separates the provenance of a mapping from its effect on acceptance.
/// </summary>
public sealed record RequirementMapping(string RequirementId, string Basis, bool Required = false, string? Source = null, string? Rationale = null);

/// <summary>
/// Holds its own measurable criterion, independently of coverage of supporting requirements.
/// </summary>
public sealed record Gate(string Id, string MilestoneId, string Title, string Criterion, RequirementMapping[]? Requirements = null,
    string? Owner = null, bool Required = true);

/// <summary>
/// A scheduled occurrence. The same test code can be due at several gates with independent results.
/// </summary>
public sealed record AcceptanceTest(string Id, string GateId, string Title, string Criterion, string? RequirementId = null,
    string? Code = null, bool Required = true);

/// <summary>
/// A proposal can enter the inbox before the team commits to a milestone or knows an implementation.
/// </summary>
public sealed record BacklogItem(string Id, string Title, string Kind = "Proposal", string State = "Proposed",
    string? Description = null, string? MilestoneId = null, string? GateId = null, string? Owner = null, string? Due = null,
    string Priority = "Normal", bool Blocking = false, string[]? RequirementIds = null, string[]? DependsOn = null,
    string? Prerequisite = null, string? Acceptance = null, string? Source = null, string? SupersededBy = null);

/// <summary>
/// Records direct applicability when a business scenario has no process steps yet.
/// </summary>
public sealed record ScenarioLink(string RequirementId, string DomainId, string ScenarioId, bool Linked = true);

/// <summary>
/// The source, environment and revision distinguish local observations from production evidence.
/// </summary>
public sealed record Observation(string Id, string GateId, string Target, string TargetId, string Stage, string Result,
    string Summary, string Source, string Environment, string? Revision = null, string? Expires = null, string? ObservedOn = null);

/// <summary>
/// Keeps a historic result tied to exactly the criterion that was reviewed.
/// </summary>
public sealed record Evidence(Observation Observation, string Scope, string Actor, DateTimeOffset RecordedAt);

/// <summary>
/// Preserves a human judgement even after a change invalidates its applicability.
/// </summary>
public sealed record Decision(string MilestoneId, string? GateId, string Outcome, string Reason, string Scope,
    string Actor, DateTimeOffset RecordedAt);

/// <summary>
/// A single comparable obligation retains the text the reviewer actually saw.
/// </summary>
public sealed record Obligation(string Key, string Text);

/// <summary>
/// Captures agreed scope without freezing implementation progress.
/// </summary>
public sealed record Baseline(string MilestoneId, string Name, Obligation[] Scope, string Actor, DateTimeOffset RecordedAt);

/// <summary>
/// Keeps identities, references and dependency graphs valid at the time of each change.
/// </summary>
public static class Planning
{
    /// <summary>
    /// Rejects missing or unbounded values before they can become durable identifiers.
    /// </summary>
    public static string Text(string? value, string field, int limit = 4000)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > limit || value.Contains('\0', StringComparison.Ordinal))
        {
            throw new PlanningException($"{field} is required and must fit within {limit} characters.");
        }

        return value.Trim();
    }

    /// <summary>
    /// Human-readable IDs are stable and never inferred from titles.
    /// </summary>
    public static string Id(string? id)
    {
        string key = Text(id, "ID", 200);
        if (key != id || key.Any(char.IsControl))
        {
            throw new PlanningException("Use an ID without surrounding whitespace or control characters.");
        }

        return key;
    }

    internal static void Choice(string value, params ReadOnlySpan<string> choices)
    {
        if (string.IsNullOrEmpty(value) || !choices.Contains(value))
        {
            throw new PlanningException("Choose one of " + string.Join(", ", choices.ToArray()) + ".");
        }
    }

    internal static string? Optional(string? value, int limit = 4000) =>
        string.IsNullOrWhiteSpace(value) ? null : Text(value, "Text", limit);

    internal static DateOnly? Date(string? value) => string.IsNullOrEmpty(value) ? null :
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? date : throw new PlanningException("Use a calendar date in yyyy-MM-dd format.");

    internal static string[] References(string[]? ids, IEnumerable<string> available)
    {
        string[] values = ids ?? [];
        if (values.Length > 500 || values.Distinct(StringComparer.Ordinal).Count() != values.Length ||
            values.Except(available, StringComparer.Ordinal).Any())
        {
            throw new PlanningException("Use at most 500 distinct references from this workspace.");
        }

        return values;
    }

    internal static void ValidateDependencies(string id, string[]? dependencies, Dictionary<string, string[]> graph)
    {
        string[] direct = References(dependencies, graph.Keys);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(direct);
        while (pending.TryPop(out string? next))
        {
            if (next == id)
            {
                throw new PlanningException("This dependency would create a cycle.");
            }

            if (visited.Add(next))
            {
                foreach (string child in graph[next])
                {
                    pending.Push(child);
                }
            }
        }
    }

    internal static string Fingerprint(IEnumerable<Obligation> entries)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (Obligation entry in entries.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(entry.Key + "\0" + entry.Text + "\0"));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
