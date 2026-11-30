using Epic.Designer.Data.Sql;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;
namespace Epic.ContractTests;

/// <summary>
/// Exercises the Designer application and deployment schema through their public ports.
/// </summary>
public sealed class DesignerTests
{
    /// <summary>
    /// Proves key composition survives a Workspace table rename without exposing either module's rows.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-typed-deployment")]
    public void DeploymentOwnership_SurvivesAWorkspaceTableRename()
    {
        var model = new ModelBuilder();
        WorkspaceDataModel.Configure(model);
        DesignerDataModel.Configure(model);
        IMutableEntityType workspace = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == "Workspaces");
        workspace.SetTableName("InstallationWorkspaces");

        DesignerDataModel.ConfigureOwnership(model, WorkspaceDataModel.WorkspaceKey, WorkspaceDataModel.ProviderConnectionKey);

        IMutableEntityType domain = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == "DesignerDomains");
        Assert.Contains(domain.GetForeignKeys(), key => key.PrincipalEntityType == workspace
            && key.Properties.Single().Name == "WorkspaceId" && key.DeleteBehavior == DeleteBehavior.Restrict);
        foreach (string table in new[] { "DesignerProcessFlows", "DesignerScenarios" })
        {
            IMutableEntityType workflow = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == table);
            Assert.Contains(workflow.GetForeignKeys(), key => key.PrincipalEntityType == domain
                && key.Properties.Select(property => property.Name).SequenceEqual(["WorkspaceId", "DomainId"]));
        }
    }

}
