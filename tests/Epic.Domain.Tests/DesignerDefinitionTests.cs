using Epic.Designer.Domain;
using Xunit;
using Model = Epic.Designer.Domain.Domain;

namespace Epic.Domain.Tests;

[Trait("Requirement", "designer-domain-definitions")]
public sealed class DesignerDefinitionTests
{
    private static Model NewDomain() => Model.Create(Guid.NewGuid(), "Pricing", "Prices energy contracts.", null, null, null, "Draft");

    private static ConceptDefinition Concept(Model domain, string name, string? kind) =>
        domain.SaveConcept(null, name, "A definition.", kind, null, "Draft", null);

    [Fact]
    public void Create_RequiresAWorkspaceNameAndPurposeAndAKnownStatus()
    {
        Assert.Throws<DefinitionRuleException>(() => Model.Create(Guid.Empty, "Pricing", "Purpose", null, null, null, "Draft"));
        Assert.Throws<DefinitionRuleException>(() => Model.Create(Guid.NewGuid(), " ", "Purpose", null, null, null, "Draft"));
        Assert.Throws<DefinitionRuleException>(() => Model.Create(Guid.NewGuid(), "Pricing", "", null, null, null, "Draft"));
        Assert.Throws<DefinitionRuleException>(() => Model.Create(Guid.NewGuid(), "Pricing", "Purpose", null, null, null, "Reviewed"));

        var domain = Model.Create(Guid.NewGuid(), "  Pricing ", "Purpose", null, null, null, "Approved");
        Assert.Equal("Pricing", domain.Definition.Name);
        Assert.Equal("", domain.Definition.Scope);
        Assert.Equal(0, domain.Definition.Version);
    }

    [Fact]
    public void Update_AdvancesTheVersionAndRejectsAStaleEdit()
    {
        Model domain = NewDomain();

        Assert.Equal(1, domain.Update("Pricing", "New purpose.", null, null, null, "Approved", 0).Version);
        Assert.Throws<DefinitionConflictException>(() => domain.Update("Pricing", "Stale purpose.", null, null, null, "Draft", 0));
        Assert.Throws<DefinitionConflictException>(() => domain.Update("Pricing", "Stale purpose.", null, null, null, "Draft", null));
        Assert.Equal("New purpose.", domain.Definition.Purpose);
    }

    [Fact]
    public void SaveConcept_RejectsAStaleEditAnUnknownConceptAndAnUnknownKind()
    {
        Model domain = NewDomain();
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        Assert.Equal(0, order.Version);

        Assert.Equal(1, domain.SaveConcept(order.Id, "Order", "An accepted order.", "AggregateRoot", null, "Approved", 0).Version);
        Assert.Throws<DefinitionConflictException>(() => domain.SaveConcept(order.Id, "Order", "Stale.", "AggregateRoot", null, "Draft", 0));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveConcept("CON-unknown", "Other", "Text.", null, null, "Draft", 0));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveConcept(null, "Other", "Text.", "Service", null, "Draft", null));
        Assert.Equal("An accepted order.", Assert.Single(domain.Concepts).Definition);
    }

    [Fact]
    public void Names_AreUniqueWithoutRegardToAsciiCaseInTheirOwnScope()
    {
        Model domain = NewDomain();
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition quote = Concept(domain, "Quote", "ValueObject");

        Assert.Throws<DefinitionRuleException>(() => Concept(domain, "ORDER", null));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveConcept(quote.Id, "order", "Text.", "ValueObject", null, "Draft", 0));
        Assert.Equal("order", domain.SaveConcept(order.Id, "order", "Renamed in place.", "AggregateRoot", null, "Draft", 0).Name);
        // SQLite NOCASE folds ASCII only, so the aggregate keeps these two apart as well.
        Assert.NotEqual(Concept(domain, "Ärger", null).Id, Concept(domain, "ärger", null).Id);

        domain.SaveField(order.Id, null, "Amount", "decimal", true, null, null);
        Assert.Throws<DefinitionRuleException>(() => domain.SaveField(order.Id, null, "amount", "int", false, null, null));
        Assert.Equal("Amount", domain.SaveField(quote.Id, null, "Amount", "decimal", true, null, null).Name);
    }

    [Fact]
    public void SaveField_RequiresItsOwnConceptAnExplicitRequiredFlagAndTheRetainedVersion()
    {
        Model domain = NewDomain();
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition quote = Concept(domain, "Quote", "ValueObject");
        FieldDefinition amount = domain.SaveField(quote.Id, null, "Amount", "decimal", true, null, null);

        Assert.Throws<DefinitionRuleException>(() => domain.SaveField(quote.Id, null, "Currency", "string", null, null, null));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveField(order.Id, amount.Id, "Amount", "decimal", true, null, 0));
        Assert.Throws<DefinitionConflictException>(() => domain.SaveField(quote.Id, amount.Id, "Amount", "decimal", false, null, 1));
        Assert.Equal(1, domain.SaveField(quote.Id, amount.Id, "Amount", "money", true, null, 0).Version);

        Assert.Throws<DefinitionRuleException>(() => domain.RemoveField(order.Id, amount.Id, 1));
        Assert.Throws<DefinitionConflictException>(() => domain.RemoveField(quote.Id, amount.Id, 0));
        Assert.Throws<DefinitionConflictException>(() => domain.RemoveField(quote.Id, amount.Id, null));
        domain.RemoveField(quote.Id, amount.Id, 1);
        Assert.Empty(domain.Fields);
    }

    [Fact]
    public void Relationship_IsReplacedOrRemovedOnlyAtItsRetainedVersion()
    {
        Model domain = NewDomain();
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition client = Concept(domain, "Client", "AggregateRoot");
        ConceptDefinition broker = Concept(domain, "Broker", "AggregateRoot");

        Assert.Equal(0, domain.SaveRelationship(order.Id, "buyer", client.Id, "References").Version);
        Assert.Throws<DefinitionConflictException>(() => domain.SaveRelationship(order.Id, "seller", broker.Id, "References", 7));
        Assert.Equal(0, domain.SaveRelationship(order.Id, "seller", broker.Id, "References").Version);
        Assert.Throws<DefinitionConflictException>(() => domain.SaveRelationship(order.Id, "buyer", broker.Id, "References"));
        Assert.Throws<DefinitionConflictException>(() => domain.SaveRelationship(order.Id, "buyer", broker.Id, "References", 1));
        Assert.Equal(client.Id, Assert.Single(domain.Relationships, edge => edge.Role == "buyer").TargetId);

        ConceptRelationship replaced = domain.SaveRelationship(order.Id, "buyer", broker.Id, "References", 0);
        Assert.Equal(1, replaced.Version);
        Assert.Equal(broker.Id, replaced.TargetId);

        Assert.Throws<DefinitionConflictException>(() => domain.RemoveRelationship(order.Id, " buyer ", 0));
        Assert.Throws<DefinitionConflictException>(() => domain.RemoveRelationship(order.Id, "buyer", null));
        DefinitionRuleException missingRole = Assert.Throws<DefinitionRuleException>(() => domain.RemoveRelationship(order.Id, " ", 1));
        Assert.Equal("Role is required.", missingRole.Message);
        domain.RemoveRelationship(order.Id, " buyer ", 1);
        Assert.Equal("seller", Assert.Single(domain.Relationships).Role);
    }

    [Fact]
    public void Containment_NeedsClassifiedEndsAndNeverOwnsAnAggregateRoot()
    {
        Model domain = NewDomain();
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition client = Concept(domain, "Client", "AggregateRoot");
        ConceptDefinition note = Concept(domain, "Note", null);
        ConceptDefinition line = Concept(domain, "Line", "Entity");
        ConceptDefinition money = Concept(domain, "Money", "ValueObject");

        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(order.Id, "client", client.Id, "Contains"));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(note.Id, "lines", line.Id, "Contains"));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(order.Id, "note", note.Id, "Contains"));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(money.Id, "lines", line.Id, "Contains"));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(order.Id, "lines", line.Id, "Owns"));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(order.Id, "lines", line.Id, null));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(order.Id, " ", line.Id, "Contains"));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(order.Id, "lines", "CON-unknown", "Contains"));
        Assert.Empty(domain.Relationships);

        domain.SaveRelationship(order.Id, "lines", line.Id, "Contains");
        domain.SaveRelationship(line.Id, "price", money.Id, "Contains");
        domain.SaveRelationship(order.Id, "client", client.Id, "References");
        domain.SaveRelationship(note.Id, "about", order.Id, "References");
        Assert.Equal(4, domain.Relationships.Count);
    }

    [Fact]
    public void Containment_GivesAnEntityOneOwnerAndForbidsCycles()
    {
        Model domain = NewDomain();
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition invoice = Concept(domain, "Invoice", "AggregateRoot");
        ConceptDefinition line = Concept(domain, "Line", "Entity");
        ConceptDefinition money = Concept(domain, "Money", "ValueObject");
        ConceptDefinition amount = Concept(domain, "Amount", "ValueObject");
        domain.SaveRelationship(order.Id, "lines", line.Id, "Contains");
        domain.SaveRelationship(money.Id, "amount", amount.Id, "Contains");

        DefinitionRuleException secondOwner = Assert.Throws<DefinitionRuleException>(() =>
            domain.SaveRelationship(invoice.Id, "lines", line.Id, "Contains"));
        Assert.Contains("one containing", secondOwner.Message, StringComparison.Ordinal);
        DefinitionRuleException cycle = Assert.Throws<DefinitionRuleException>(() =>
            domain.SaveRelationship(amount.Id, "money", money.Id, "Contains"));
        Assert.Contains("cycle", cycle.Message, StringComparison.Ordinal);
        Assert.Throws<DefinitionRuleException>(() => domain.SaveRelationship(money.Id, "self", money.Id, "Contains"));

        // The same owner may hold an entity under a second role, and a value object may have several owners.
        domain.SaveRelationship(order.Id, "archivedLines", line.Id, "Contains");
        domain.SaveRelationship(order.Id, "total", money.Id, "Contains");
        domain.SaveRelationship(invoice.Id, "total", money.Id, "Contains");
        Assert.Equal(5, domain.Relationships.Count);
    }

    [Fact]
    public void Reclassification_KeepsTheContainmentGraphValid()
    {
        Model domain = NewDomain();
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition line = Concept(domain, "Line", "Entity");
        ConceptDefinition money = Concept(domain, "Money", "ValueObject");
        ConceptDefinition note = Concept(domain, "Note", null);
        domain.SaveRelationship(order.Id, "lines", line.Id, "Contains");
        domain.SaveRelationship(line.Id, "price", money.Id, "Contains");
        ConceptRelationship incomingReference = domain.SaveRelationship(note.Id, "about", line.Id, "References");
        ConceptRelationship outgoingReference = domain.SaveRelationship(line.Id, "note", note.Id, "References");

        Assert.Throws<DefinitionRuleException>(() => domain.SaveConcept(order.Id, "Order", "Text.", "Entity", null, "Draft", 0));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveConcept(line.Id, "Line", "Text.", "AggregateRoot", null, "Draft", 0));
        Assert.Throws<DefinitionRuleException>(() => domain.SaveConcept(money.Id, "Money", "Text.", null, null, "Draft", 0));

        Assert.Equal("ValueObject", domain.SaveConcept(line.Id, "Line", "Text.", "ValueObject", null, "Draft", 0).Kind);
        Assert.Contains(incomingReference, domain.Relationships);
        Assert.Contains(outgoingReference, domain.Relationships);
        Assert.Throws<DefinitionRuleException>(() => domain.SaveConcept(money.Id, "Money", "Text.", "Entity", null, "Draft", 0));

        domain.RemoveRelationship(order.Id, "lines", 0);
        Assert.Equal("Entity", domain.SaveConcept(order.Id, "Order", "Text.", "Entity", null, "Draft", 0).Kind);
        Assert.Throws<DefinitionRuleException>(() => domain.RemoveRelationship(order.Id, "lines", 0));
    }

    [Fact]
    public void CreateMember_AddsTheConceptAndItsOwnershipOrNeither()
    {
        Model domain = NewDomain();
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");

        (ConceptDefinition line, ConceptRelationship[] roles) =
            domain.CreateMember(order.Id, "Line", "One ordered product.", "Entity", null, "Draft", "lines");
        Assert.Equal(line.Id, Assert.Single(roles).TargetId);

        Assert.Throws<DefinitionRuleException>(() => domain.CreateMember(order.Id, "Other", "Text.", "Entity", null, "Draft", "lines"));
        Assert.Throws<DefinitionRuleException>(() => domain.CreateMember(order.Id, "Client", "Text.", "AggregateRoot", null, "Draft", "client"));
        Assert.Throws<DefinitionRuleException>(() => domain.CreateMember(order.Id, "line", "Text.", "Entity", null, "Draft", "more"));
        Assert.Throws<DefinitionRuleException>(() => domain.CreateMember("CON-unknown", "Part", "Text.", "Entity", null, "Draft", "parts"));
        Assert.Equal(2, domain.Concepts.Count);
        Assert.Single(domain.Relationships);
    }

    [Fact]
    public void Restore_RejectsDefinitionsOfAnotherDomain()
    {
        var definition = new DomainDefinition("DOM-1", Guid.NewGuid(), "Pricing", "Purpose", "", "", "", "Draft");
        var concept = new ConceptDefinition("CON-1", "DOM-1", "Order", "Text.", "AggregateRoot", "", "Draft");

        Assert.Throws<DefinitionRuleException>(() => Model.Restore(definition, [concept with { DomainId = "DOM-2" }], [], []));
        Assert.Throws<DefinitionRuleException>(() => Model.Restore(definition, [concept],
            [new FieldDefinition("FIELD-1", "DOM-1", "CON-2", "Amount", "decimal", true, "")], []));
        Assert.Throws<DefinitionRuleException>(() => Model.Restore(definition, [concept], [],
            [new ConceptRelationship("DOM-1", "CON-1", "lines", "CON-2", "Contains")]));
        Assert.Throws<DefinitionRuleException>(() => Model.Restore(definition with { WorkspaceId = Guid.Empty }, [concept], [], []));
        Assert.Single(Model.Restore(definition, [concept], [], []).Concepts);
    }
}
