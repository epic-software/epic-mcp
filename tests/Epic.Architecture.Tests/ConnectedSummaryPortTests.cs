using System.Reflection;
using Epic.Index;

namespace Epic.Architecture.Tests;

[Property("Requirement", "index-module")]
public sealed class ConnectedSummaryPortTests
{
    private static Assembly Sut => System.Reflection.Assembly.Load("Epic.Index.Data.Remote");

    [Test]
    public async Task ConnectedStorage_ImplementsNoStoragePortOfTheLocalDocuments()
    {
        // Arrange
        Assembly remote = Sut;

        // Act
        string[] actual = [.. remote.GetTypes().Where(type => typeof(IIndexUnitOfWork).IsAssignableFrom(type) || typeof(IDocumentPayloads).IsAssignableFrom(type))
            .Select(type => type.Name)];

        // Assert
        // An upload to a host goes through its own service. A stub of the local storage would follow every change of its ports.
        await Assert.That(actual).IsEmpty();
    }

    [Test]
    public async Task Summaries_ReadDocumentsThroughAPortThatCannotUpload()
    {
        // Arrange
        ParameterInfo[] ports = typeof(IndexSummaries).GetConstructors().Single().GetParameters();

        // Act
        string[] actual = [.. ports.Where(port => Members(port.ParameterType).Any(member => member.Name == nameof(IIndexDocuments.UploadAsync)))
            .Select(port => port.ParameterType.Name)];

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    // An interface does not list the members of the interfaces it extends, so they are gathered here.
    private static IEnumerable<MethodInfo> Members(Type port) =>
        port.GetInterfaces().Append(port).SelectMany(type => type.GetMethods());
}
