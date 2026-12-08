namespace Epic.Designer.Domain;

/// <summary>
/// Guards the rules that apply within a domain regardless of the client.
/// </summary>
internal static class DefinitionRules
{
    /// <summary>
    /// Normalizes input before it is compared or persisted.
    /// </summary>
    /// <param name="value">Authored input; null becomes an empty string.</param>
    /// <param name="label">The field label used in validation messages.</param>
    /// <param name="max">The inclusive UTF-16 character limit after trimming; defaults to 100,000.</param>
    /// <param name="required">True to reject an empty normalized result.</param>
    /// <returns>The trimmed text.</returns>
    /// <exception cref="DefinitionRuleException">Required text is empty or the normalized length exceeds the limit.</exception>
    internal static string Text(string? value, string label, int max = 100_000, bool required = false)
    {
        var normalized = value?.Trim() ?? "";
        if (required && normalized.Length == 0)
        {
            throw new DefinitionRuleException($"{label} is required.");
        }

        if (normalized.Length > max)
        {
            throw new DefinitionRuleException($"{label} must be at most {max} characters.");
        }

        return normalized;
    }

    /// <summary>
    /// Keeps relationship slot identity consistent across every edit.
    /// </summary>
    internal static string Role(string? value) => Text(value, "Role", 120, required: true);

    /// <summary>
    /// Admits concept and field names before the aggregate compares their canonical keys.
    /// </summary>
    internal static string Name(string? value)
    {
        string name = Text(value, "Name", 200, required: true);
        return name.Contains('\0', StringComparison.Ordinal)
            ? throw new DefinitionRuleException("Name cannot contain a null character.")
            : name;
    }

    /// <summary>
    /// Prevents review states outside the published model.
    /// </summary>
    internal static string Status(string? value) => value is "Draft" or "Approved" ? value :
        throw new DefinitionRuleException("Review status must be Draft or Approved.");

    /// <summary>
    /// Allows definitions to remain unclassified while the model is being drafted.
    /// </summary>
    internal static string? Kind(string? value) => value is null or "AggregateRoot" or "Entity" or "ValueObject" ? value :
        throw new DefinitionRuleException("Kind must be null, AggregateRoot, Entity or ValueObject.");

    /// <summary>
    /// Checks classification, ownership and reachability before a link can be committed.
    /// </summary>
    /// <remarks>
    /// References require only domain ownership. Contains requires classified endpoints, excludes
    /// aggregate roots as targets, prevents cycles and restricts an Entity to one containing source.
    /// A ValueObject cannot contain an Entity. The candidate's existing source-role slot is excluded
    /// when checking replacement ownership and reachability.
    /// </remarks>
    internal static void Validate(ConceptRelationship edge, ConceptDefinition source, ConceptDefinition target, IReadOnlyList<ConceptRelationship> links)
    {
        if (source.DomainId != edge.DomainId || target.DomainId != edge.DomainId)
        {
            throw new DefinitionRuleException("Both definitions must belong to the selected domain.");
        }

        if (edge.Kind == "References")
        {
            return;
        }

        if (edge.Kind != "Contains")
        {
            throw new DefinitionRuleException("Relationship must be Contains or References.");
        }

        if (source.Kind is null || target.Kind is not ("Entity" or "ValueObject"))
        {
            throw new DefinitionRuleException("Only classified definitions can contain entities or value objects. Aggregate roots are referenced independently.");
        }

        if (source.Kind == "ValueObject" && target.Kind == "Entity")
        {
            throw new DefinitionRuleException("A value object can contain other value objects only.");
        }

        ConceptRelationship[] others = links.Where(link => link.Kind == "Contains" && (link.SourceId != edge.SourceId || link.Role != edge.Role)).ToArray();
        if (target.Kind == "Entity" && others.Any(link => link.TargetId == target.Id && link.SourceId != source.Id))
        {
            throw new DefinitionRuleException("An entity definition can have one containing definition. Use References for shared artifacts.");
        }

        ILookup<string, string> outgoing = others.ToLookup(link => link.SourceId, link => link.TargetId);
        var pending = new Stack<string>([target.Id]);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (pending.TryPop(out var next))
        {
            if (next == source.Id)
            {
                throw new DefinitionRuleException("Containment cannot form a cycle.");
            }

            if (visited.Add(next))
            {
                foreach (var child in outgoing[next])
                {
                    pending.Push(child);
                }
            }
        }
    }
}
