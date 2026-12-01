namespace Epic.Designer.Domain;

/// <summary>
/// Owns the definitions, fields and relationship graph that must change consistently within a domain.
/// </summary>
/// <remarks>
/// Mutations require external synchronization. Collection properties expose live views. Updates require
/// the exact retained version and increment it with overflow checking.
/// An update with another version is a <see cref="DefinitionConflictException"/>, the one stale-edit check.
/// Text admission and graph rules have one home in <see cref="DefinitionRules"/>.
/// </remarks>
public sealed class Domain
{
    private readonly Dictionary<string, ConceptDefinition> _concepts;
    private readonly Dictionary<string, FieldDefinition> _fields;
    private readonly Dictionary<(string Source, string Role), ConceptRelationship> _relationships;

    private Domain(DomainDefinition domain, IEnumerable<ConceptDefinition> concepts, IEnumerable<FieldDefinition> fields, IEnumerable<ConceptRelationship> relationships)
    {
        if (domain.WorkspaceId == Guid.Empty)
        {
            throw new DefinitionRuleException("The domain must belong to a workspace.");
        }

        Definition = domain;
        _concepts = concepts.ToDictionary(item => item.Id, StringComparer.Ordinal);
        _fields = fields.ToDictionary(item => item.Id, StringComparer.Ordinal);
        _relationships = relationships.ToDictionary(item => (item.SourceId, item.Role));
        if (_concepts.Values.Any(item => item.DomainId != domain.Id)
            || _fields.Values.Any(item => item.DomainId != domain.Id || !_concepts.ContainsKey(item.ConceptId))
            || _relationships.Values.Any(item => item.DomainId != domain.Id
                || !_concepts.ContainsKey(item.SourceId) || !_concepts.ContainsKey(item.TargetId)))
        {
            throw new DefinitionRuleException("All definitions and relationships must belong to this domain.");
        }
    }

    /// <summary>
    /// Preserves identity while the authored boundary is edited.
    /// </summary>
    public DomainDefinition Definition { get; private set; }

    /// <summary>
    /// Prevents callers from changing domain membership outside aggregate operations.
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
    public static Domain Create(Guid workspaceId, string? name, string? purpose, string? scope, string? exclusions, string? notes, string? status) =>
        new(NewDomain($"DOM-{Guid.NewGuid()}", workspaceId, name, purpose, scope, exclusions, notes, status, 0), [], [], []);

    /// <summary>
    /// Restores retained values without normalizing or rewriting authored descriptions.
    /// </summary>
    /// <remarks>
    /// Checks unique dictionary keys and domain ownership, including field and relationship endpoints.
    /// Does not replay text validation, version changes or the full containment policy. The store owns
    /// integrity checks for persisted records outside these membership checks.
    /// </remarks>
    public static Domain Restore(DomainDefinition domain, IEnumerable<ConceptDefinition> concepts, IEnumerable<FieldDefinition> fields, IEnumerable<ConceptRelationship> relationships) =>
        new(domain, concepts, fields, relationships);

    /// <summary>
    /// Rejects a stale edit while keeping domain identity stable.
    /// </summary>
    public DomainDefinition Update(string? name, string? purpose, string? scope, string? exclusions, string? notes, string? status, long? expectedVersion)
    {
        Definition = NewDomain(Definition.Id, Definition.WorkspaceId, name, purpose, scope, exclusions, notes, status, NextVersion(expectedVersion, Definition.Version));
        return Definition;
    }

    /// <summary>
    /// Preserves ownership and graph validity when a definition is reclassified.
    /// </summary>
    /// <remarks>
    /// A null ID creates a concept; otherwise the ID must belong to this domain and expectedVersion
    /// must match. Names are unique within the domain using ASCII case folding, matching SQLite NOCASE.
    /// Removing an aggregate-root classification requires reassigning its contained members first.
    /// </remarks>
    public ConceptDefinition SaveConcept(string? id, string? name, string? definition, string? kind, string? notes, string? status, long? expectedVersion)
    {
        ConceptDefinition? previous = id is null ? null : RequireConcept(id);
        ConceptDefinition row = NewConcept(id, name, definition, kind, notes, status, NextVersion(expectedVersion, previous?.Version));
        UniqueName(row.Name, _concepts.Values.Where(item => item.Id != row.Id).Select(item => item.Name));
        if (previous is not null && previous.Kind != row.Kind)
        {
            ConceptRelationship[] containment = _relationships.Values.Where(edge => edge.Kind == "Contains").ToArray();
            if (previous.Kind == "AggregateRoot" && containment.Any(edge => edge.SourceId == id))
            {
                throw new DefinitionRuleException("Reassign owned members before changing an aggregate root classification.");
            }

            foreach (ConceptRelationship edge in containment.Where(edge => edge.SourceId == id || edge.TargetId == id))
            {
                DefinitionRules.Validate(edge, edge.SourceId == id ? row : RequireConcept(edge.SourceId),
                    edge.TargetId == id ? row : RequireConcept(edge.TargetId), containment);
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
        var edge = new ConceptRelationship(Definition.Id, sourceId, DefinitionRules.Role(role), member.Id, "Contains", Definition.Version);
        if (_relationships.ContainsKey((sourceId, edge.Role)))
        {
            throw new DefinitionRuleException("This role is already linked. Edit the existing relationship instead.");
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
    /// Source and target must belong to this domain. The exact source ID and role identify the slot.
    /// A free slot accepts creation without an expected version. An occupied slot requires the exact retained
    /// version. The domain version advances past removed versions so an old edit cannot target a recreated role.
    /// </remarks>
    public ConceptRelationship SaveRelationship(string sourceId, string? role, string? targetId, string? kind, long? expectedVersion = null)
    {
        ConceptDefinition source = RequireConcept(sourceId);
        ConceptDefinition target = RequireConcept(DefinitionRules.Text(targetId, "Target", required: true));
        string slot = DefinitionRules.Role(role);
        ConceptRelationship? retained = _relationships.GetValueOrDefault((sourceId, slot));
        if (retained is null && expectedVersion.HasValue)
        {
            throw new DefinitionConflictException("This relationship was removed. Reload it before editing.");
        }

        long version = retained is null ? Definition.Version : NextVersion(expectedVersion, retained.Version);
        var edge = new ConceptRelationship(Definition.Id, sourceId, slot, target.Id, kind ?? "", version);
        DefinitionRules.Validate(edge, source, target, _relationships.Values.ToArray());
        _relationships[(sourceId, edge.Role)] = edge;
        return edge;
    }

    /// <summary>
    /// Releases a role without deleting either definition.
    /// </summary>
    /// <param name="sourceId">The concept that holds the role.</param>
    /// <param name="role">The role of the slot, with surrounding whitespace ignored.</param>
    /// <param name="expectedVersion">The version of the relationship the caller read.</param>
    /// <exception cref="DefinitionRuleException">The role is invalid or the slot is free.</exception>
    /// <exception cref="DefinitionConflictException">The relationship changed since the caller read it.</exception>
    public void RemoveRelationship(string sourceId, string? role, long? expectedVersion)
    {
        (string Source, string Role) key = (sourceId, DefinitionRules.Role(role));
        if (!_relationships.TryGetValue(key, out ConceptRelationship? retained))
        {
            throw new DefinitionRuleException("Relationship not found.");
        }

        long nextVersion = NextVersion(expectedVersion, retained.Version);
        Definition = Definition with { Version = Math.Max(checked(Definition.Version + 1), nextVersion) };
        _relationships.Remove(key);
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
        var row = new FieldDefinition(id ?? $"FIELD-{Guid.NewGuid()}", Definition.Id, conceptId, DefinitionRules.Name(name),
            DefinitionRules.Text(dataType, "Data type", 120, true), required ?? throw new DefinitionRuleException("Required must be true or false."),
            DefinitionRules.Text(notes, "Notes"), NextVersion(expectedVersion, previous?.Version));
        UniqueName(row.Name, _fields.Values.Where(item => item.ConceptId == conceptId && item.Id != row.Id).Select(item => item.Name));
        _fields[row.Id] = row;
        return row;
    }

    /// <summary>
    /// Preserves ownership checks when a field is removed.
    /// </summary>
    /// <param name="conceptId">The concept that owns the field.</param>
    /// <param name="id">The field to remove.</param>
    /// <param name="expectedVersion">The version of the field the caller read.</param>
    /// <exception cref="DefinitionRuleException">The concept has no such field.</exception>
    /// <exception cref="DefinitionConflictException">The field changed since the caller read it.</exception>
    public void RemoveField(string conceptId, string id, long? expectedVersion)
    {
        NextVersion(expectedVersion, RequireField(conceptId, id).Version);
        _fields.Remove(id);
    }

    private ConceptDefinition RequireConcept(string? id) => id is not null && _concepts.TryGetValue(id, out ConceptDefinition? concept)
        ? concept : throw new DefinitionRuleException("Concept not found in this domain.");

    private FieldDefinition RequireField(string conceptId, string id) => _fields.TryGetValue(id, out FieldDefinition? field) && field.ConceptId == conceptId
        ? field : throw new DefinitionRuleException("Field not found in this definition.");

    private static DomainDefinition NewDomain(string id, Guid workspaceId, string? name, string? purpose, string? scope, string? exclusions, string? notes, string? status, long version) =>
        new(id, workspaceId, DefinitionRules.Text(name, "Name", 200, true), DefinitionRules.Text(purpose, "Purpose", required: true), DefinitionRules.Text(scope, "Scope"),
            DefinitionRules.Text(exclusions, "Exclusions"), DefinitionRules.Text(notes, "Notes"), DefinitionRules.Status(status), version);

    private ConceptDefinition NewConcept(string? id, string? name, string? definition, string? kind, string? notes, string? status, long version) =>
        new(id ?? $"CON-{Guid.NewGuid()}", Definition.Id, DefinitionRules.Name(name), DefinitionRules.Text(definition, "Definition", required: true),
            DefinitionRules.Kind(kind), DefinitionRules.Text(notes, "Notes"), DefinitionRules.Status(status), version);

    private static long NextVersion(long? expected, long? current)
    {
        if (current is null)
        {
            return 0;
        }

        if (expected != current)
        {
            throw new DefinitionConflictException("This item changed. Reload it before editing.");
        }

        return checked(current.Value + 1);
    }

    private static void UniqueName(string name, IEnumerable<string> names)
    {
        // Match SQLite NOCASE so the aggregate and storage reject the same names.
        static string Key(string text) => string.Concat(text.Select(character => character is >= 'A' and <= 'Z' ? (char)(character + 32) : character));
        if (names.Any(existing => Key(existing) == Key(name)))
        {
            throw new DefinitionRuleException("This name is already in use in the selected scope.");
        }
    }
}
