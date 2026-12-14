using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.Domain.Tests;

/// <summary>
/// Pins the name rules of <see cref="Folder.Admit"/>, which admits a folder for an index whose folders a storage knows.
/// </summary>
public sealed class FolderAdmitTests
{
    [Test]
    [EpicRequirement("index-domain")]
    public async Task Admit_WindowsSafeName_KeepsTheNameUnderAnIdentityOfItsOwn()
    {
        // Arrange

        // Act
        var folder = Folder.Admit("Field notes 2026");

        // Assert
        await Assert.That(folder.Name).IsEqualTo("Field notes 2026");
        await Assert.That(folder.Id).IsNotEqualTo(Guid.Empty);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task Admit_NameOfTheLongestLength_KeepsTheName()
    {
        // Arrange
        var name = new string('n', Folder.MaximumNameLength);

        // Act
        var folder = Folder.Admit(name);

        // Assert
        await Assert.That(folder.Name).IsEqualTo(name);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task Admit_NameOverTheLongestLength_ThrowsRuleWithTheBound()
    {
        // Arrange
        var name = new string('n', Folder.MaximumNameLength + 1);

        // Act
        Func<Folder> act = () => Folder.Admit(name);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Message, refusal.Member)).IsEqualTo(("Use a folder name of up to 255 characters.", "name"));
    }

    [Test]
    [EpicRequirement("index-domain")]
    [Arguments("", "Supply nonblank text for 'name'.")]
    [Arguments("   ", "Supply nonblank text for 'name'.")]
    [Arguments(" Field notes", "Use a single Windows-safe name.")]
    [Arguments("Field notes ", "Use a single Windows-safe name.")]
    [Arguments("Field notes.", "Use a single Windows-safe name.")]
    [Arguments("Field:notes", "Use a single Windows-safe name.")]
    [Arguments("Field/notes", "Use a single Windows-safe name.")]
    [Arguments("Field\tnotes", "Use a single Windows-safe name.")]
    [Arguments("con", "Windows device names cannot be used.")]
    [Arguments("NUL.notes", "Windows device names cannot be used.")]
    [Arguments("COM1", "Windows device names cannot be used.")]
    [Arguments("lpt9.notes", "Windows device names cannot be used.")]
    public async Task Admit_NameThatBreaksANamingRule_ThrowsRuleWithThatRule(string name, string message)
    {
        // Arrange

        // Act
        Func<Folder> act = () => Folder.Admit(name);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo(message);
    }
}
