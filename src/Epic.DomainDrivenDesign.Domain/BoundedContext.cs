namespace Epic.DomainDrivenDesign.Domain;

/// <summary>
/// Owns the definitions, fields and relationship graph that must change consistently within a context.
/// </summary>
/// <remarks>
/// Mutations require external synchronization. Collection properties expose live views. Updates require
/// the exact retained version and increment it with overflow checking; new items start at version zero.
/// Text admission and graph rules have one home in <see cref="DefinitionRules"/>.
/// </remarks>
public sealed class BoundedContext
{
    private readonly Dictionary<string, ConceptDefinition> _concepts;
    private readonly Dictionary<string, FieldDefinition> _fields;
    private readonly Dictionary<(string Source, string Role), ConceptRelationship> _relationships;

    private BoundedContext(ContextDefinition context, IEnumerable<ConceptDefinition> concepts, IEnumerable<FieldDefinition> fields, IEnumerable<ConceptRelationship> relationships)
    {
        Definition = context;
        _concepts = concepts.ToDictionary(item => item.Id, StringComparer.Ordinal);
        _fields = fields.ToDictionary(item => item.Id, StringComparer.Ordinal);
        _relationships = relationships.ToDictionary(item => (item.SourceId, item.Role));
        if (_concepts.Values.Any(item => item.ContextId != context.Id)
            || _fields.Values.Any(item => item.ContextId != context.Id || !_concepts.ContainsKey(item.ConceptId))
            || _relationships.Values.Any(item => item.ContextId != context.Id
                || !_concepts.ContainsKey(item.SourceId) || !_concepts.ContainsKey(item.TargetId)))
        {
            throw new DefinitionRuleViolation("All definitions and relationships must belong to this bounded context.");
        }
    }

    /// <summary>
    /// Preserves identity while the authored boundary is edited.
    /// </summary>
    public ContextDefinition Definition { get; private set; }

    /// <summary>
    /// Prevents callers from changing context membership outside aggregate operations.
    /// </summary>
    public IReadOnlyCollection<ConceptDefinition> Concepts => _concepts.Values;

    /// <summary>
    /// Preserves field ownership across edits.
    /// </summary>
    public IReadOnlyCollection<FieldDefinition> Fields => _fields.Values;

    /// <summary>
    /// Keeps graph changes behind containment validation.
    /// </summary>
    public IReadOnlyCollection<ConceptRelationship> Relationships => _relationships.Values;

    /// <summary>
    /// Admits the boundary before persistence can create it.
    /// </summary>
    public static BoundedContext Create(string? name, string? purpose, string? scope, string? exclusions, string? notes, string? status) =>
        new(NewContext($"CTX-{Guid.NewGuid()}", name, purpose, scope, exclusions, notes, status, 0), [], [], []);

    /// <summary>
    /// Restores retained values without normalizing or rewriting authored descriptions.
    /// </summary>
    /// <remarks>
    /// Checks unique dictionary keys and context ownership, including field and relationship endpoints.
    /// Does not replay text validation, version changes or the full containment policy. The store owns
    /// integrity checks for persisted records outside these membership checks.
    /// </remarks>
    public static BoundedContext Restore(ContextDefinition context, IEnumerable<ConceptDefinition> concepts, IEnumerable<FieldDefinition> fields, IEnumerable<ConceptRelationship> relationships) =>
        new(context, concepts, fields, relationships);

    /// <summary>
    /// Rejects a stale edit while keeping context identity stable.
    /// </summary>
    public ContextDefinition Update(string? name, string? purpose, string? scope, string? exclusions, string? notes, string? status, long? expectedVersion)
    {
        Definition = NewContext(Definition.Id, name, purpose, scope, exclusions, notes, status, NextVersion(expectedVersion, Definition.Version));
        return Definition;
    }

    /// <summary>
    /// Preserves ownership and graph validity when a definition is reclassified.
    /// </summary>
    /// <remarks>
    /// A null ID creates a concept; otherwise the ID must belong to this context and expectedVersion
    /// must match. Names are unique within the context using ASCII case folding, matching SQLite NOCASE.
    /// Removing an aggregate-root classification requires reassigning its contained members first.
    /// </remarks>
    public ConceptDefinition SaveConcept(string? id, string? name, string? definition, string? kind, string? notes, string? status, long? expectedVersion)
    {
        ConceptDefinition? previous = id is null ? null : RequireConcept(id);
        ConceptDefinition row = NewConcept(id, name, definition, kind, notes, status, NextVersion(expectedVersion, previous?.Version));
        UniqueName(row.Name, _concepts.Values.Where(item => item.Id != row.Id).Select(item => item.Name));
        if (previous is not null && previous.Kind != row.Kind)
        {
            if (previous.Kind == "AggregateRoot" && _relationships.Values.Any(edge => edge.SourceId == id && edge.Kind == "Contains"))
            {
                throw new DefinitionRuleViolation("Reassign owned members before changing an aggregate root classification.");
            }

            foreach (ConceptRelationship? edge in _relationships.Values.Where(edge => edge.SourceId == id || edge.TargetId == id))
            {
                DefinitionRules.Validate(edge, edge.SourceId == id ? row : RequireConcept(edge.SourceId),
                    edge.TargetId == id ? row : RequireConcept(edge.TargetId), _relationships.Values.ToArray());
            }
        }
        _concepts[row.Id] = row;
        return row;
    }

    /// <summary>
    /// Admits a member and its ownership together so rejected containment leaves no orphan definition.
    /// </summary>
    public (ConceptDefinition ConceptDefinition, ConceptRelationship[] Relationships) CreateMember(string sourceId, string? name, string? definition,
        string? kind, string? notes, string? status, string? role)
    {
        ConceptDefinition source = RequireConcept(sourceId);
        ConceptDefinition member = NewConcept(null, name, definition, kind, notes, status, 0);
        UniqueName(member.Name, _concepts.Values.Select(item => item.Name));
        var edge = new ConceptRelationship(Definition.Id, sourceId, DefinitionRules.Text(role, "Role", 120, true), member.Id, "Contains");
        if (_relationships.ContainsKey((sourceId, edge.Role)))
        {
            throw new DefinitionRuleViolation("This role is already linked. Edit the existing relationship instead.");
        }

        DefinitionRules.Validate(edge, source, member, _relationships.Values.ToArray());
        _concepts.Add(member.Id, member);
        _relationships.Add((sourceId, edge.Role), edge);
        return (member, _relationships.Values.Where(item => item.SourceId == sourceId).OrderBy(item => item.Role, StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// Keeps reference and containment rules independent of the persistence provider.
    /// </summary>
    /// <remarks>
    /// Source and target must belong to this context. The exact source ID and role identify the slot;
    /// saving that slot replaces its previous relationship. Renaming a role requires removing the old slot.
    /// </remarks>
    public ConceptRelationship SaveRelationship(string sourceId, string? role, string? targetId, string? kind)
    {
        ConceptDefinition source = RequireConcept(sourceId);
        ConceptDefinition target = RequireConcept(DefinitionRules.Text(targetId, "Target", required: true));
        var edge = new ConceptRelationship(Definition.Id, sourceId, DefinitionRules.Text(role, "Role", 120, true), target.Id, kind ?? "");
        DefinitionRules.Validate(edge, source, target, _relationships.Values.ToArray());
        _relationships[(sourceId, edge.Role)] = edge;
        return edge;
    }

    /// <summary>
    /// Releases a role without deleting either definition.
    /// </summary>
    public void RemoveRelationship(string sourceId, string role)
    {
        if (!_relationships.Remove((sourceId, role)))
        {
            throw new DefinitionRuleViolation("Relationship not found.");
        }
    }

    /// <summary>
    /// Rejects stale field edits and changes to another definition's fields.
    /// </summary>
    /// <remarks>
    /// Null ID creates a field. Updates require the retained version. Required must be explicitly true
    /// or false. Names are unique within the owning concept using ASCII case folding.
    /// </remarks>
    public FieldDefinition SaveField(string conceptId, string? id, string? name, string? dataType, bool? required, string? notes, long? expectedVersion)
    {
        RequireConcept(conceptId);
        FieldDefinition? previous = id is null ? null : RequireField(conceptId, id);
        var row = new FieldDefinition(id ?? $"FIELD-{Guid.NewGuid()}", Definition.Id, conceptId, DefinitionRules.Text(name, "Name", 200, true),
            DefinitionRules.Text(dataType, "Data type", 120, true), required ?? throw new DefinitionRuleViolation("Required must be true or false."),
            DefinitionRules.Text(notes, "Notes"), NextVersion(expectedVersion, previous?.Version));
        UniqueName(row.Name, _fields.Values.Where(item => item.ConceptId == conceptId && item.Id != row.Id).Select(item => item.Name));
        _fields[row.Id] = row;
        return row;
    }

    /// <summary>
    /// Preserves ownership checks when a field is removed.
    /// </summary>
    public void RemoveField(string conceptId, string id)
    {
        RequireField(conceptId, id);
        _fields.Remove(id);
    }

    private ConceptDefinition RequireConcept(string id) => _concepts.GetValueOrDefault(id)
        ?? throw new DefinitionRuleViolation("Concept not found in this bounded context.");

    private FieldDefinition RequireField(string conceptId, string id) => _fields.TryGetValue(id, out FieldDefinition? field) && field.ConceptId == conceptId
        ? field : throw new DefinitionRuleViolation("Field not found in this definition.");

    private static ContextDefinition NewContext(string id, string? name, string? purpose, string? scope, string? exclusions, string? notes, string? status, long version) =>
        new(id, DefinitionRules.Text(name, "Name", 200, true), DefinitionRules.Text(purpose, "Purpose", required: true), DefinitionRules.Text(scope, "Scope"),
            DefinitionRules.Text(exclusions, "Exclusions"), DefinitionRules.Text(notes, "Notes"), DefinitionRules.Status(status), version);

    private ConceptDefinition NewConcept(string? id, string? name, string? definition, string? kind, string? notes, string? status, long version) =>
        new(id ?? $"CON-{Guid.NewGuid()}", Definition.Id, DefinitionRules.Text(name, "Name", 200, true), DefinitionRules.Text(definition, "Definition", required: true),
            DefinitionRules.Kind(kind), DefinitionRules.Text(notes, "Notes"), DefinitionRules.Status(status), version);

    private static long NextVersion(long? expected, long? current)
    {
        if (current is null)
        {
            return 0;
        }

        if (expected != current)
        {
            throw new DefinitionRuleViolation("This item changed. Reload it before editing.");
        }

        return checked(current.Value + 1);
    }

    private static void UniqueName(string name, IEnumerable<string> names)
    {
        // Match SQLite NOCASE so the aggregate and storage reject the same names.
        static string Key(string text) => string.Concat(text.Select(character => character is >= 'A' and <= 'Z' ? (char)(character + 32) : character));
        if (names.Any(existing => Key(existing) == Key(name)))
        {
            throw new DefinitionRuleViolation("This name is already in use in the selected scope.");
        }
    }
}
