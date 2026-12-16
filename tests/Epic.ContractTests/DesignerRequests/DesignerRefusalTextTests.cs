using System.Text.RegularExpressions;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Modules.Designer.Requests;
using Epic.Requests;
using Epic.Testing;

namespace Epic.ContractTests.DesignerRequests;

/// <summary>
/// Verifies that the refusals of the typed Designer requests send a model only to what every kind of installation
/// offers: the tools designer_catalog, designer_read and designer_change, and the request types of a shared host.
/// </summary>
[Property("Boundary", "Contract")]
public sealed partial class DesignerRefusalTextTests
{
    private static readonly string[] s_toolsEverywhere = ["designer_catalog", "designer_read", "designer_change"];

    /// <summary>
    /// The message and the advice of each refusal that a failure of a service becomes, for every cause of a conflict
    /// and with and without a version, name no other tool and no request type that a shared host lacks.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Refusals_EveryCause_NameOnlyWhatEveryInstallationOffers()
    {
        // Arrange
        string[] sharedTypes = [.. DesignerRequestCatalog.Create(InstallationKind.Shared).Requests.Select(request => request.Type.Name)];
        Exception[] failures =
        [
            .. Enum.GetValues<DesignerConflictReason>().Select(reason => new DesignerConflictException("The model changed.", reason)),
            new DesignerValidationException("Name is required."),
            new DesignerNotFoundException("The domain is unavailable."),
            new DesignerStorageException("The storage stopped answering.", outcomeUnknown: true),
            new DesignerStorageException("The storage is unavailable.", outcomeUnknown: false)
        ];

        // Act
        string[] texts =
        [
            .. failures.SelectMany(failure => new[] { true, false }.Select(checksVersion =>
                DesignerRefusals.Of(failure, new DesignerRefusalContext(checksVersion, StepField: "input.stepId"))))
                .SelectMany(refusal => new[] { refusal.Message, refusal.Next ?? "" })
        ];

        // Assert
        await Assert.That(texts.SelectMany(text => ToolName().Matches(text).Select(match => match.Value)).Distinct().Except(s_toolsEverywhere))
            .IsEmpty();
        await Assert.That(texts.SelectMany(text => TypeName().Matches(text).Select(match => match.Value)).Distinct().Except(sharedTypes))
            .IsEmpty();
    }

    [GeneratedRegex(@"\bdesigner_[a-z_]+\b")]
    private static partial Regex ToolName();

    [GeneratedRegex(@"\bdesigner\.[a-z_]+\b")]
    private static partial Regex TypeName();
}
