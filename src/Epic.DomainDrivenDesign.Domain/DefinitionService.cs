namespace Epic.DomainDrivenDesign.Domain;

/// <summary>
/// Coordinates model editing through the aggregate and a provider-independent transaction boundary.
/// </summary>
public sealed class DefinitionService(IDefinitionStorageService store)
{
    /// <summary>
    /// Keeps read consistency in the storage adapter.
    /// </summary>
    public DefinitionSnapshot Read(CancellationToken cancellationToken) => store.Read(cancellationToken);

    /// <summary>
    /// Admits boundary changes through the domain before persistence commits them.
    /// </summary>
    public ContextDefinition SaveContext(ContextInput input, string? id, CancellationToken cancellationToken) => Execute(() => id is null
        ? store.Add(BoundedContext.Create(input.Name, input.Purpose, input.Scope, input.Exclusions, input.Notes, input.ReviewStatus).Definition, cancellationToken)
        : store.Edit(id, model => model.Update(input.Name, input.Purpose, input.Scope, input.Exclusions, input.Notes, input.ReviewStatus, input.ExpectedVersion), cancellationToken));

    /// <summary>
    /// Keeps definition changes inside their owning context's transaction.
    /// </summary>
    public ConceptDefinition SaveConcept(string contextId, ConceptInput input, string? id, CancellationToken cancellationToken) => Execute(() =>
        store.Edit(contextId, model => model.SaveConcept(id, input.Name, input.Definition, input.Kind, input.Notes, input.ReviewStatus, input.ExpectedVersion), cancellationToken));

    /// <summary>
    /// Returns the member only after its containment is committed with it.
    /// </summary>
    public MemberResult CreateMember(string contextId, string sourceId, ConceptInput input, string role, CancellationToken cancellationToken) => Execute(() =>
        store.Edit(contextId, model =>
        {
            (ConceptDefinition ConceptDefinition, ConceptRelationship[] Relationships) member = model.CreateMember(sourceId, input.Name, input.Definition, input.Kind, input.Notes, input.ReviewStatus, role);
            return new MemberResult(member.ConceptDefinition, member.Relationships);
        }, cancellationToken));

    /// <summary>
    /// Applies graph invariants before a relationship is saved.
    /// </summary>
    public ConceptRelationship SaveRelationship(string contextId, string sourceId, RelationshipInput input, CancellationToken cancellationToken) => Execute(() =>
        store.Edit(contextId, model => model.SaveRelationship(sourceId, input.Role, input.TargetId, input.Kind), cancellationToken));

    /// <summary>
    /// Removes a role through its owning aggregate.
    /// </summary>
    public void RemoveRelationship(string contextId, string sourceId, string role, CancellationToken cancellationToken) => Execute(() =>
        store.Edit(contextId, model => { model.RemoveRelationship(sourceId, role); return true; }, cancellationToken));

    /// <summary>
    /// Preserves definition ownership when a field is edited.
    /// </summary>
    public FieldDefinition SaveField(string contextId, string conceptId, FieldInput input, string? id, CancellationToken cancellationToken) => Execute(() =>
        store.Edit(contextId, model => model.SaveField(conceptId, id, input.Name, input.DataType, input.Required, input.Notes, input.ExpectedVersion), cancellationToken));

    /// <summary>
    /// Preserves definition ownership when a field is removed.
    /// </summary>
    public void RemoveField(string contextId, string conceptId, string id, CancellationToken cancellationToken) => Execute(() =>
        store.Edit(contextId, model => { model.RemoveField(conceptId, id); return true; }, cancellationToken));

    private static T Execute<T>(Func<T> command)
    {
        try { return command(); }
        catch (DefinitionRuleViolation error) { throw new DefinitionEditException(error.Message, error); }
    }
}
