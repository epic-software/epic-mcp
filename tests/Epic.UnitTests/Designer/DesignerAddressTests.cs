using Epic.Designer.Addresses;
using Epic.Testing;

namespace Epic.UnitTests.Designer;

/// <summary>
/// Verifies the addresses of Designer: each kind is written in one form and read back to the same target, and every
/// other spelling is refused.
/// </summary>
public sealed class DesignerAddressTests
{
    private const string Workspace = "epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e";
    private const string Domain = Workspace + "/domains/DOM-1";
    private static readonly Guid s_workspace = new("1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e");
    private static readonly Guid s_flow = new("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfWorkspace_ReadBack_GivesTheWorkspace()
    {
        // Act
        string address = DesignerAddress.OfWorkspace(s_workspace);

        // Assert
        await Assert.That(address).IsEqualTo(Workspace);
        await Assert.That(DesignerAddress.ReadWorkspace(address)).IsEqualTo(new DesignerWorkspaceTarget(s_workspace));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfDomain_ReadBack_GivesTheDomain()
    {
        // Act
        string address = DesignerAddress.OfDomain(s_workspace, "DOM-1");

        // Assert
        await Assert.That(address).IsEqualTo(Domain);
        await Assert.That(DesignerAddress.ReadDomain(address)).IsEqualTo(new DesignerDomainTarget(s_workspace, "DOM-1"));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfConcept_ReadBack_GivesTheConcept()
    {
        // Act
        string address = DesignerAddress.OfConcept(s_workspace, "DOM-1", "CON-2");

        // Assert
        await Assert.That(address).IsEqualTo(Domain + "/concepts/CON-2");
        await Assert.That(DesignerAddress.ReadConcept(address)).IsEqualTo(new DesignerConceptTarget(s_workspace, "DOM-1", "CON-2"));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfField_ReadBack_GivesTheField()
    {
        // Act
        string address = DesignerAddress.OfField(s_workspace, "DOM-1", "CON-2", "FIELD-3");

        // Assert
        await Assert.That(address).IsEqualTo(Domain + "/concepts/CON-2/fields/FIELD-3");
        await Assert.That(DesignerAddress.ReadField(address)).IsEqualTo(new DesignerFieldTarget(s_workspace, "DOM-1", "CON-2", "FIELD-3"));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfRelationship_RoleWithReservedCharacters_IsEscapedAndReadBack()
    {
        // Act
        string address = DesignerAddress.OfRelationship(s_workspace, "DOM-1", "CON-2", "lines/open items");

        // Assert
        await Assert.That(address).IsEqualTo(Domain + "/relationships/CON-2/lines%2Fopen%20items");
        await Assert.That(DesignerAddress.ReadRelationship(address))
            .IsEqualTo(new DesignerRelationshipTarget(s_workspace, "DOM-1", "CON-2", "lines/open items"));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfScenario_IdOutsideAscii_IsEscapedAndReadBack()
    {
        // Act
        string address = DesignerAddress.OfScenario(s_workspace, "DOM-1", "größe?#1");

        // Assert
        await Assert.That(address).IsEqualTo(Domain + "/scenarios/gr%C3%B6%C3%9Fe%3F%231");
        await Assert.That(DesignerAddress.ReadScenario(address)).IsEqualTo(new DesignerScenarioTarget(s_workspace, "DOM-1", "größe?#1"));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfFlow_ReadBack_GivesTheFlow()
    {
        // Act
        string address = DesignerAddress.OfFlow(s_workspace, "DOM-1", s_flow);

        // Assert
        await Assert.That(address).IsEqualTo(Domain + "/flows/0f8fad5b-d9cb-469f-a165-70867728950e");
        await Assert.That(DesignerAddress.ReadFlow(address)).IsEqualTo(new DesignerFlowTarget(s_workspace, "DOM-1", s_flow));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfStep_ReadBack_GivesTheStepOfItsFlow()
    {
        // Arrange
        var step = new Guid("8e3b2c4d-5f6a-4b7c-9d8e-9f0a1b2c3d4e");

        // Act
        string address = DesignerAddress.OfStep(s_workspace, "DOM-1", s_flow, step);

        // Assert
        await Assert.That(address).IsEqualTo(Domain + "/flows/0f8fad5b-d9cb-469f-a165-70867728950e/steps/8e3b2c4d-5f6a-4b7c-9d8e-9f0a1b2c3d4e");
        await Assert.That(DesignerAddress.ReadStep(address)).IsEqualTo(new DesignerStepTarget(s_workspace, "DOM-1", s_flow, step));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task OfRequirement_IdWithReservedCharacters_IsEscapedAndReadBack()
    {
        // Act
        string address = DesignerAddress.OfRequirement(s_workspace, "REQ 1/a");

        // Assert
        await Assert.That(address).IsEqualTo(Workspace + "/requirements/REQ%201%2Fa");
        await Assert.That(DesignerAddress.ReadRequirement(address)).IsEqualTo(new DesignerRequirementTarget(s_workspace, "REQ 1/a"));
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    [Arguments(Workspace + "/requirements")]
    [Arguments(Workspace + "/requirements/")]
    [Arguments(Workspace + "/requirements/REQ-1/steps")]
    [Arguments(Workspace + "/Requirements/REQ-1")]
    [Arguments(Workspace + "/requirements/REQ%2d1")]
    [Arguments(Workspace + "/requirements/%20REQ-1")]
    [Arguments(Domain + "/requirements/REQ-1")]
    [Arguments("epic://designer/1D7C2E5A-0B4F-4C3D-9E8A-6F5B4A3C2D1E/requirements/REQ-1")]
    public async Task ReadRequirement_OtherSpelling_IsRefused(string address)
    {
        // Act
        DesignerRequirementTarget? read = DesignerAddress.ReadRequirement(address);

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    [Arguments("EPIC://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/DOM-1")]
    [Arguments("epic://index/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/DOM-1")]
    [Arguments("epic://designer/1D7C2E5A-0B4F-4C3D-9E8A-6F5B4A3C2D1E/domains/DOM-1")]
    [Arguments("epic://designer/{1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e}/domains/DOM-1")]
    [Arguments("epic://designer/1d7c2e5a0b4f4c3d9e8a6f5b4a3c2d1e/domains/DOM-1")]
    [Arguments("epic://designer/00000000-0000-0000-0000-000000000000/domains/DOM-1")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/DOM-1/")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e//domains/DOM-1")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/Domains/DOM-1")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/DOM%2d1")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/DOM 1")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/%20DOM-1")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/%zz")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e/domains/DOM-1/concepts/CON-2")]
    [Arguments("epic://designer/1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e")]
    [Arguments("")]
    public async Task ReadDomain_OtherSpelling_IsRefused(string address)
    {
        // Act
        DesignerDomainTarget? read = DesignerAddress.ReadDomain(address);

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    [Arguments(Domain + "/flows/0F8FAD5B-D9CB-469F-A165-70867728950E")]
    [Arguments(Domain + "/flows/0f8fad5bd9cb469fa16570867728950e")]
    [Arguments(Domain + "/flows/00000000-0000-0000-0000-000000000000")]
    [Arguments(Domain + "/flows/first")]
    [Arguments(Domain + "/scenarios/0f8fad5b-d9cb-469f-a165-70867728950e")]
    public async Task ReadFlow_FlowIdNotInItsOneForm_IsRefused(string address)
    {
        // Act
        DesignerFlowTarget? read = DesignerAddress.ReadFlow(address);

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    [Arguments(Domain + "/relationships/CON-2")]
    [Arguments(Domain + "/relationships/CON-2/lines/open")]
    [Arguments(Domain + "/relationships/CON-2/lines%2fopen")]
    [Arguments(Domain + "/relationships/CON-2/lines%20")]
    public async Task ReadRelationship_OtherSpelling_IsRefused(string address)
    {
        // Act
        DesignerRelationshipTarget? read = DesignerAddress.ReadRelationship(address);

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    [Arguments(Domain + "/concepts/CON-2/fields/FIELD-3")]
    [Arguments(Domain + "/scenarios/accept-order")]
    [Arguments(Domain + "/relationships/CON-2/lines")]
    [Arguments(Domain + "/flows/0f8fad5b-d9cb-469f-a165-70867728950e")]
    public async Task ReadConcept_AddressOfAnotherKind_IsRefused(string address)
    {
        // Act
        DesignerConceptTarget? read = DesignerAddress.ReadConcept(address);

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("designer-typed-requests")]
    [Arguments(" lines")]
    [Arguments("lines ")]
    [Arguments(" ")]
    public async Task OfRelationship_RoleThatReadingRefuses_Throws(string role)
    {
        // Act
        Func<string> write = () => DesignerAddress.OfRelationship(s_workspace, "DOM-1", "CON-2", role);

        // Assert
        await Assert.That(write).ThrowsExactly<ArgumentOutOfRangeException>();
    }
}
