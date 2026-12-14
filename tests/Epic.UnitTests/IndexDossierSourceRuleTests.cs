using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Pins the executive summary rules of a source upload: a dossier without a summary gets one with its first source,
/// and a dossier with one keeps it.
/// </summary>
public sealed class IndexDossierSourceRuleTests
{
    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments("")]
    [Arguments("  ")]
    public async Task RefusalOfSummary_DossierWithoutASummaryAndUploadWithoutOne_IsAConflict(string current)
    {
        // Arrange

        // Act
        UploadRejection? refusal = DossierSourceRules.RefusalOfSummary(current, null);

        // Assert
        await Assert.That(refusal).IsEqualTo(new UploadRejection.Conflict("Add an executive summary to upload dossier sources."));
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RefusalOfSummary_UploadWithAnotherSummaryThanTheDossierHas_IsAConflict()
    {
        // Arrange

        // Act
        UploadRejection? refusal = DossierSourceRules.RefusalOfSummary("The pump holds.", "The pump fails.");

        // Assert
        await Assert.That(refusal).IsEqualTo(
            new UploadRejection.Conflict("The dossier already has a different executive summary. Reopen it before uploading."));
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments("", "The pump holds.")]
    [Arguments("The pump holds.", null)]
    [Arguments("The pump holds.", "The pump holds.")]
    public async Task RefusalOfSummary_SummaryThatGoesWithTheDossier_IsNull(string current, string? given)
    {
        // Arrange

        // Act
        UploadRejection? refusal = DossierSourceRules.RefusalOfSummary(current, given);

        // Assert
        await Assert.That(refusal).IsNull();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments("", "The pump fails.", "The pump fails.")]
    [Arguments(" ", "The pump fails.", "The pump fails.")]
    [Arguments("The pump holds.", null, "The pump holds.")]
    [Arguments("The pump holds.", "The pump fails.", "The pump holds.")]
    public async Task SummaryAfter_CurrentAndGivenSummary_IsTheOneTheDossierHasOrElseTheGivenOne(string current, string? given, string expected)
    {
        // Arrange

        // Act
        string summary = DossierSourceRules.SummaryAfter(current, given);

        // Assert
        await Assert.That(summary).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SummaryAfter_NeitherTheDossierNorTheUploadHasASummary_ThrowsArgumentNull()
    {
        // Arrange

        // Act
        Func<string> act = () => DossierSourceRules.SummaryAfter("", null);

        // Assert
        ArgumentNullException error = (await Assert.That(act).ThrowsExactly<ArgumentNullException>())!;
        await Assert.That(error.ParamName).IsEqualTo("given");
    }
}
