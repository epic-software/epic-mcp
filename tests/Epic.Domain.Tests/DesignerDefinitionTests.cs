using Epic.Designer.Domain;
using Model = Epic.Designer.Domain.Domain;

namespace Epic.Domain.Tests;

/// <summary>
/// Exercises Designer definition rules directly against in-memory aggregates.
/// </summary>
[Property("Requirement", "designer-domain-definitions")]
public sealed class DesignerDefinitionTests
{
    private Model Sut { get; } = NewDomain();

    private static Model NewDomain() => Model.Create(Guid.NewGuid(), "Pricing", "Prices energy contracts.", null, null, null, "Draft");

    private static ConceptDefinition Concept(Model domain, string name, string? kind) =>
        domain.SaveConcept(null, name, "A definition.", kind, null, "Draft", null);

    [Test]
    public async Task Create_RequiresAWorkspaceNameAndPurposeAndAKnownStatus()
    {
        // Arrange

        // Act
        Func<Model> act = () => Model.Create(Guid.Empty, "Pricing", "Purpose", null, null, null, "Draft");

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Model.Create(Guid.NewGuid(), " ", "Purpose", null, null, null, "Draft")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Model.Create(Guid.NewGuid(), "Pricing", "", null, null, null, "Draft")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Model.Create(Guid.NewGuid(), "Pricing", "Purpose", null, null, null, "Reviewed")).ThrowsExactly<DefinitionRuleException>();

        var domain = Model.Create(Guid.NewGuid(), "  Pricing ", "Purpose", null, null, null, "Approved");
        await Assert.That(domain.Definition.Name).IsEqualTo("Pricing");
        await Assert.That(domain.Definition.Scope).IsEqualTo("");
        await Assert.That(domain.Definition.Version).IsEqualTo(0);
    }

    [Test]
    public async Task Update_AdvancesTheVersionAndRejectsAStaleEdit()
    {
        // Arrange
        Model domain = Sut;

        // Act
        var actual = domain.Update("Pricing", "New purpose.", null, null, null, "Approved", 0).Version;

        // Assert
        await Assert.That(actual).IsEqualTo(1);
        await Assert.That(() => domain.Update("Pricing", "Stale purpose.", null, null, null, "Draft", 0)).ThrowsExactly<DefinitionConflictException>();
        await Assert.That(() => domain.Update("Pricing", "Stale purpose.", null, null, null, "Draft", null)).ThrowsExactly<DefinitionConflictException>();
        await Assert.That(domain.Definition.Purpose).IsEqualTo("New purpose.");
    }

    [Test]
    public async Task SaveConcept_RejectsAStaleEditAnUnknownConceptAndAnUnknownKind()
    {
        // Arrange
        Model domain = Sut;

        // Act
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");

        // Assert
        await Assert.That(order.Version).IsEqualTo(0);

        await Assert.That(domain.SaveConcept(order.Id, "Order", "An accepted order.", "AggregateRoot", null, "Approved", 0).Version).IsEqualTo(1);
        await Assert.That(() => domain.SaveConcept(order.Id, "Order", "Stale.", "AggregateRoot", null, "Draft", 0)).ThrowsExactly<DefinitionConflictException>();
        await Assert.That(() => domain.SaveConcept("CON-unknown", "Other", "Text.", null, null, "Draft", 0)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveConcept(null, "Other", "Text.", "Service", null, "Draft", null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That((domain.Concepts.Single()).Definition).IsEqualTo("An accepted order.");
    }

    /// <summary>
    /// Rejects equal invariant uppercase keys inside their scope while preserving authored casing.
    /// </summary>
    [Test]
    public async Task Names_AreUniqueByInvariantUppercaseKeyInTheirOwnScope()
    {
        // Arrange
        Model domain = Sut;
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition quote = Concept(domain, "Quote", "ValueObject");

        // Act
        Func<ConceptDefinition> act = () => Concept(domain, "ORDER", null);

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveConcept(quote.Id, "order", "Text.", "ValueObject", null, "Draft", 0)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(domain.SaveConcept(order.Id, "order", "Renamed in place.", "AggregateRoot", null, "Draft", 0).Name).IsEqualTo("order");
        Concept(domain, "ärger", null);
        await Assert.That(() => Concept(domain, "Ärger", null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(Concept(domain, "Größe", null).Name).IsEqualTo("Größe");
        await Assert.That(Concept(domain, "GRÖẞE", null).Name).IsEqualTo("GRÖẞE");

        domain.SaveField(order.Id, null, "Amount", "decimal", true, null, null);
        await Assert.That(() => domain.SaveField(order.Id, null, "amount", "int", false, null, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(domain.SaveField(quote.Id, null, "Amount", "decimal", true, null, null).Name).IsEqualTo("Amount");
        await Assert.That(domain.SaveField(order.Id, null, "Größe", "Text", false, null, null).Name).IsEqualTo("Größe");
        await Assert.That(domain.SaveField(order.Id, null, "GRÖẞE", "Text", false, null, null).Name).IsEqualTo("GRÖẞE");
    }

    [Test]
    public async Task SaveField_RequiresItsOwnConceptAnExplicitRequiredFlagAndTheRetainedVersion()
    {
        // Arrange
        Model domain = Sut;
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition quote = Concept(domain, "Quote", "ValueObject");
        FieldDefinition amount = domain.SaveField(quote.Id, null, "Amount", "decimal", true, null, null);

        // Act
        Func<FieldDefinition> act = () => domain.SaveField(quote.Id, null, "Currency", "string", null, null, null);

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveField(order.Id, amount.Id, "Amount", "decimal", true, null, 0)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveField(quote.Id, amount.Id, "Amount", "decimal", false, null, 1)).ThrowsExactly<DefinitionConflictException>();
        await Assert.That(domain.SaveField(quote.Id, amount.Id, "Amount", "money", true, null, 0).Version).IsEqualTo(1);

        await Assert.That(() => domain.RemoveField(order.Id, amount.Id, 1)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.RemoveField(quote.Id, amount.Id, 0)).ThrowsExactly<DefinitionConflictException>();
        await Assert.That(() => domain.RemoveField(quote.Id, amount.Id, null)).ThrowsExactly<DefinitionConflictException>();
        domain.RemoveField(quote.Id, amount.Id, 1);
        await Assert.That(domain.Fields).IsEmpty();
    }

    [Test]
    public async Task Relationship_IsReplacedOrRemovedOnlyAtItsRetainedVersion()
    {
        // Arrange
        Model domain = Sut;
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition client = Concept(domain, "Client", "AggregateRoot");
        ConceptDefinition broker = Concept(domain, "Broker", "AggregateRoot");

        // Act
        var actual = domain.SaveRelationship(order.Id, "buyer", client.Id, "References").Version;

        // Assert
        await Assert.That(actual).IsEqualTo(0);
        await Assert.That(() => domain.SaveRelationship(order.Id, "seller", broker.Id, "References", 7)).ThrowsExactly<DefinitionConflictException>();
        await Assert.That(domain.SaveRelationship(order.Id, "seller", broker.Id, "References").Version).IsEqualTo(0);
        await Assert.That(() => domain.SaveRelationship(order.Id, "buyer", broker.Id, "References")).ThrowsExactly<DefinitionConflictException>();
        await Assert.That(() => domain.SaveRelationship(order.Id, "buyer", broker.Id, "References", 1)).ThrowsExactly<DefinitionConflictException>();
        await Assert.That((domain.Relationships.Where(edge => edge.Role == "buyer").Single()).TargetId).IsEqualTo(client.Id);

        ConceptRelationship replaced = domain.SaveRelationship(order.Id, "buyer", broker.Id, "References", 0);
        await Assert.That(replaced.Version).IsEqualTo(1);
        await Assert.That(replaced.TargetId).IsEqualTo(broker.Id);

        await Assert.That(() => domain.RemoveRelationship(order.Id, " buyer ", 0)).ThrowsExactly<DefinitionConflictException>();
        await Assert.That(() => domain.RemoveRelationship(order.Id, "buyer", null)).ThrowsExactly<DefinitionConflictException>();
        DefinitionRuleException missingRole = (await Assert.That(() => domain.RemoveRelationship(order.Id, " ", 1)).ThrowsExactly<DefinitionRuleException>())!;
        await Assert.That(missingRole.Message).IsEqualTo("Role is required.");
        domain.RemoveRelationship(order.Id, " buyer ", 1);
        await Assert.That((domain.Relationships.Single()).Role).IsEqualTo("seller");
    }

    [Test]
    public async Task Containment_NeedsClassifiedEndsAndNeverOwnsAnAggregateRoot()
    {
        // Arrange
        Model domain = Sut;
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition client = Concept(domain, "Client", "AggregateRoot");
        ConceptDefinition note = Concept(domain, "Note", null);
        ConceptDefinition line = Concept(domain, "Line", "Entity");
        ConceptDefinition money = Concept(domain, "Money", "ValueObject");

        // Act
        Func<ConceptRelationship> act = () => domain.SaveRelationship(order.Id, "client", client.Id, "Contains");

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveRelationship(note.Id, "lines", line.Id, "Contains")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveRelationship(order.Id, "note", note.Id, "Contains")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveRelationship(money.Id, "lines", line.Id, "Contains")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveRelationship(order.Id, "lines", line.Id, "Owns")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveRelationship(order.Id, "lines", line.Id, null)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveRelationship(order.Id, " ", line.Id, "Contains")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveRelationship(order.Id, "lines", "CON-unknown", "Contains")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(domain.Relationships).IsEmpty();

        domain.SaveRelationship(order.Id, "lines", line.Id, "Contains");
        domain.SaveRelationship(line.Id, "price", money.Id, "Contains");
        domain.SaveRelationship(order.Id, "client", client.Id, "References");
        domain.SaveRelationship(note.Id, "about", order.Id, "References");
        await Assert.That(domain.Relationships.Count).IsEqualTo(4);
    }

    [Test]
    public async Task Containment_GivesAnEntityOneOwnerAndForbidsCycles()
    {
        // Arrange
        Model domain = Sut;
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition invoice = Concept(domain, "Invoice", "AggregateRoot");
        ConceptDefinition line = Concept(domain, "Line", "Entity");
        ConceptDefinition money = Concept(domain, "Money", "ValueObject");
        ConceptDefinition amount = Concept(domain, "Amount", "ValueObject");
        domain.SaveRelationship(order.Id, "lines", line.Id, "Contains");
        domain.SaveRelationship(money.Id, "amount", amount.Id, "Contains");

        // Act
        Func<ConceptRelationship> act = () =>
            domain.SaveRelationship(invoice.Id, "lines", line.Id, "Contains");

        // Assert
        DefinitionRuleException secondOwner = (await Assert.That(act).ThrowsExactly<DefinitionRuleException>())!;
        await Assert.That(secondOwner.Message).Contains("one containing", StringComparison.Ordinal);
        DefinitionRuleException cycle = (await Assert.That(() =>
            domain.SaveRelationship(amount.Id, "money", money.Id, "Contains")).ThrowsExactly<DefinitionRuleException>())!;
        await Assert.That(cycle.Message).Contains("cycle", StringComparison.Ordinal);
        await Assert.That(() => domain.SaveRelationship(money.Id, "self", money.Id, "Contains")).ThrowsExactly<DefinitionRuleException>();

        // The same owner may hold an entity under a second role, and a value object may have several owners.
        domain.SaveRelationship(order.Id, "archivedLines", line.Id, "Contains");
        domain.SaveRelationship(order.Id, "total", money.Id, "Contains");
        domain.SaveRelationship(invoice.Id, "total", money.Id, "Contains");
        await Assert.That(domain.Relationships.Count).IsEqualTo(5);
    }

    [Test]
    public async Task Reclassification_KeepsTheContainmentGraphValid()
    {
        // Arrange
        Model domain = Sut;
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");
        ConceptDefinition line = Concept(domain, "Line", "Entity");
        ConceptDefinition money = Concept(domain, "Money", "ValueObject");
        ConceptDefinition note = Concept(domain, "Note", null);
        domain.SaveRelationship(order.Id, "lines", line.Id, "Contains");
        domain.SaveRelationship(line.Id, "price", money.Id, "Contains");
        ConceptRelationship incomingReference = domain.SaveRelationship(note.Id, "about", line.Id, "References");
        ConceptRelationship outgoingReference = domain.SaveRelationship(line.Id, "note", note.Id, "References");

        // Act
        Func<ConceptDefinition> act = () => domain.SaveConcept(order.Id, "Order", "Text.", "Entity", null, "Draft", 0);

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveConcept(line.Id, "Line", "Text.", "AggregateRoot", null, "Draft", 0)).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.SaveConcept(money.Id, "Money", "Text.", null, null, "Draft", 0)).ThrowsExactly<DefinitionRuleException>();

        await Assert.That(domain.SaveConcept(line.Id, "Line", "Text.", "ValueObject", null, "Draft", 0).Kind).IsEqualTo("ValueObject");
        await Assert.That(domain.Relationships).Contains(incomingReference);
        await Assert.That(domain.Relationships).Contains(outgoingReference);
        await Assert.That(() => domain.SaveConcept(money.Id, "Money", "Text.", "Entity", null, "Draft", 0)).ThrowsExactly<DefinitionRuleException>();

        domain.RemoveRelationship(order.Id, "lines", 0);
        await Assert.That(domain.SaveConcept(order.Id, "Order", "Text.", "Entity", null, "Draft", 0).Kind).IsEqualTo("Entity");
        await Assert.That(() => domain.RemoveRelationship(order.Id, "lines", 0)).ThrowsExactly<DefinitionRuleException>();
    }

    [Test]
    public async Task CreateMember_AddsTheConceptAndItsOwnershipOrNeither()
    {
        // Arrange
        Model domain = Sut;
        ConceptDefinition order = Concept(domain, "Order", "AggregateRoot");

        (ConceptDefinition line, ConceptRelationship[] roles) =
            domain.CreateMember(order.Id, "Line", "One ordered product.", "Entity", null, "Draft", "lines");

        // Act
        var actual = (roles.Single()).TargetId;

        // Assert
        await Assert.That(actual).IsEqualTo(line.Id);

        await Assert.That(() => domain.CreateMember(order.Id, "Other", "Text.", "Entity", null, "Draft", "lines")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.CreateMember(order.Id, "Client", "Text.", "AggregateRoot", null, "Draft", "client")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.CreateMember(order.Id, "line", "Text.", "Entity", null, "Draft", "more")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => domain.CreateMember("CON-unknown", "Part", "Text.", "Entity", null, "Draft", "parts")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(domain.Concepts.Count).IsEqualTo(2);
        await Assert.That(domain.Relationships).HasSingleItem();
    }

    [Test]
    public async Task Restore_RejectsDefinitionsOfAnotherDomain()
    {
        // Arrange
        var definition = new DomainDefinition("DOM-1", Guid.NewGuid(), "Pricing", "Purpose", "", "", "", "Draft");
        var concept = new ConceptDefinition("CON-1", "DOM-1", "Order", "Text.", "AggregateRoot", "", "Draft");

        // Act
        Func<Model> act = () => Model.Restore(definition, [concept with { DomainId = "DOM-2" }], [], []);

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Model.Restore(definition, [concept],
            [new FieldDefinition("FIELD-1", "DOM-1", "CON-2", "Amount", "decimal", true, "")], [])).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Model.Restore(definition, [concept], [],
            [new ConceptRelationship("DOM-1", "CON-1", "lines", "CON-2", "Contains")])).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Model.Restore(definition with { WorkspaceId = Guid.Empty }, [concept], [], [])).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(Model.Restore(definition, [concept], [], []).Concepts).HasSingleItem();
    }
}
