namespace Epic.Labs.Workspace.Definitions.Domain;

/// <summary>Guards the rules that apply within a bounded context regardless of the client.</summary>
internal static class DefinitionRules
{
    /// <summary>Normalizes input before it is compared or persisted.</summary>
    internal static string Text(string? value, string label, int max = 100_000, bool required = false)
    {
        var normalized = value?.Trim() ?? "";
        if (required && normalized.Length == 0) throw new DefinitionRuleViolation($"{label} is required.");
        if (normalized.Length > max) throw new DefinitionRuleViolation($"{label} must be at most {max} characters.");
        return normalized;
    }

    /// <summary>Prevents review states outside the published model.</summary>
    internal static string Status(string? value) => value is "Draft" or "Approved" ? value :
        throw new DefinitionRuleViolation("Review status must be Draft or Approved.");

    /// <summary>Allows definitions to remain unclassified while the model is being drafted.</summary>
    internal static string? Kind(string? value) => value is null or "AggregateRoot" or "Entity" or "ValueObject" ? value :
        throw new DefinitionRuleViolation("Kind must be null, AggregateRoot, Entity or ValueObject.");

    /// <summary>Checks classification, ownership and reachability before a link can be committed.</summary>
    internal static void Validate(ConceptRelationship edge, ConceptDefinition source, ConceptDefinition target, IReadOnlyList<ConceptRelationship> links)
    {
        if (source.ContextId != edge.ContextId || target.ContextId != edge.ContextId)
            throw new DefinitionRuleViolation("Both definitions must belong to the selected bounded context.");
        if (edge.Kind == "References") return;
        if (edge.Kind != "Contains") throw new DefinitionRuleViolation("Relationship must be Contains or References.");
        if (source.Kind is null || target.Kind is not ("Entity" or "ValueObject"))
            throw new DefinitionRuleViolation("Only classified definitions can contain entities or value objects. Aggregate roots are referenced independently.");
        if (source.Kind == "ValueObject" && target.Kind == "Entity")
            throw new DefinitionRuleViolation("A value object can contain other value objects only.");

        var others = links.Where(link => link.Kind == "Contains" && (link.SourceId != edge.SourceId || link.Role != edge.Role)).ToArray();
        if (target.Kind == "Entity" && others.Any(link => link.TargetId == target.Id && link.SourceId != source.Id))
            throw new DefinitionRuleViolation("An entity definition can have one containing definition. Use References for shared artifacts.");

        var outgoing = others.ToLookup(link => link.SourceId, link => link.TargetId);
        var pending = new Stack<string>([target.Id]);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (pending.TryPop(out var next))
        {
            if (next == source.Id) throw new DefinitionRuleViolation("Containment cannot form a cycle.");
            if (visited.Add(next))
                foreach (var child in outgoing[next]) pending.Push(child);
        }
    }
}
