using Epic.DomainDrivenDesign.Domain;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "workspace-definition-invariants")]
public sealed class DefinitionTests
{
    [Fact]
    public void CreateMember_RejectedContainmentDoesNotLeaveAnOrphanDefinition()
    {
        BoundedContext context = Create();
        ConceptDefinition source = Add(context, "Source", "ValueObject");

        Assert.Throws<DefinitionRuleViolation>(() => context.CreateMember(source.Id, "Member", "Definition", "Entity", "", "Draft", "Members"));

        Assert.Single(context.Concepts);
        Assert.Empty(context.Relationships);
    }

    [Fact]
    public void CreateMember_AnOccupiedRoleDoesNotAddAnotherDefinition()
    {
        BoundedContext context = Create();
        ConceptDefinition source = Add(context, "Source", "AggregateRoot");
        context.CreateMember(source.Id, "First", "Definition", "Entity", "", "Draft", "Members");

        Assert.Throws<DefinitionRuleViolation>(() => context.CreateMember(source.Id, "Second", "Definition", "Entity", "", "Draft", "Members"));

        Assert.Equal(2, context.Concepts.Count);
        Assert.Single(context.Relationships);
    }

    [Fact]
    public void Containment_RejectsCyclesAndMultipleOwnersWhileAllowingReferences()
    {
        BoundedContext context = Create();
        ConceptDefinition first = Add(context, "First", "Entity");
        ConceptDefinition second = Add(context, "Second", "Entity");
        ConceptDefinition third = Add(context, "Third", "Entity");
        context.SaveRelationship(first.Id, "Children", second.Id, "Contains");

        Assert.Throws<DefinitionRuleViolation>(() => context.SaveRelationship(second.Id, "Children", first.Id, "Contains"));
        Assert.Throws<DefinitionRuleViolation>(() => context.SaveRelationship(third.Id, "Children", second.Id, "Contains"));
        context.SaveRelationship(third.Id, "Shared", second.Id, "References");

        Assert.Equal(2, context.Relationships.Count);
    }

    [Fact]
    public void Reclassification_RejectsChangesThatInvalidateExistingOwnership()
    {
        BoundedContext context = Create();
        ConceptDefinition source = Add(context, "Source", "AggregateRoot");
        ConceptDefinition member = context.CreateMember(source.Id, "Member", "Definition", "Entity", "", "Draft", "Members").ConceptDefinition;

        Assert.Throws<DefinitionRuleViolation>(() => context.SaveConcept(source.Id, source.Name, source.Definition, "Entity", "", "Draft", source.Version));
        Assert.Throws<DefinitionRuleViolation>(() => context.SaveConcept(member.Id, member.Name, member.Definition, "AggregateRoot", "", "Draft", member.Version));

        Assert.Equal("AggregateRoot", context.Concepts.Single(item => item.Id == source.Id).Kind);
        Assert.Equal("Entity", context.Concepts.Single(item => item.Id == member.Id).Kind);
    }

    [Fact]
    public void Fields_EnforceOwnershipAndNameUniquenessWithinEachDefinition()
    {
        BoundedContext context = Create();
        ConceptDefinition first = Add(context, "First", null);
        ConceptDefinition second = Add(context, "Second", null);
        FieldDefinition field = context.SaveField(first.Id, null, "RecordedAt", "text", true, "", null);

        Assert.Throws<DefinitionRuleViolation>(() => context.SaveField(first.Id, null, " recordedat ", "text", false, "", null));
        Assert.Throws<DefinitionRuleViolation>(() => context.RemoveField(second.Id, field.Id));
        context.SaveField(second.Id, null, "RecordedAt", "text", false, "", null);

        Assert.Equal(2, context.Fields.Count);
    }

    [Fact]
    public void StaleEdits_DoNotReplaceTheRetainedDefinitionOrField()
    {
        BoundedContext context = Create();
        ConceptDefinition concept = Add(context, "First", null);
        ConceptDefinition saved = context.SaveConcept(concept.Id, "Updated", concept.Definition, null, "", "Draft", 0);
        Assert.Equal(1, saved.Version);
        Assert.Throws<DefinitionRuleViolation>(() => context.SaveConcept(concept.Id, "Stale", concept.Definition, null, "", "Draft", 0));
        FieldDefinition field = context.SaveField(concept.Id, null, "Field", "text", true, "", null);
        context.SaveField(concept.Id, field.Id, "Updated field", "text", true, "", 0);
        Assert.Throws<DefinitionRuleViolation>(() => context.SaveField(concept.Id, field.Id, "Stale field", "text", true, "", 0));

        Assert.Equal("Updated", Assert.Single(context.Concepts).Name);
        Assert.Equal("Updated field", Assert.Single(context.Fields).Name);
    }

    [Fact]
    public void Restore_RejectsDefinitionsFromAnotherBoundedContext()
    {
        BoundedContext first = Create();
        BoundedContext second = Create();
        ConceptDefinition foreign = Add(second, "Foreign", null);

        Assert.Throws<DefinitionRuleViolation>(() => BoundedContext.Restore(first.Definition, [foreign], [], []));
    }

    private static BoundedContext Create() => BoundedContext.Create("Payments", "Collect payments", "", "", "", "Draft");

    private static ConceptDefinition Add(BoundedContext context, string name, string? kind) =>
        context.SaveConcept(null, name, "Definition", kind, "", "Draft", null);
}
