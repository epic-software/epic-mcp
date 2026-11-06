using Epic.Ado.Connector;
using Xunit;

namespace Epic.UnitTests;

[CollectionDefinition("Azure DevOps environment", DisableParallelization = true)]
public sealed class AdoEnvironmentCollection;

[Collection("Azure DevOps environment")]
public sealed class AdoConnectionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task ConnectAsync_RejectsMissingEnvironmentCredentialsBeforeContactingAzureDevOps(string? token)
    {
        var previous = Environment.GetEnvironmentVariable("EPIC_ADO_PAT");
        try
        {
            Environment.SetEnvironmentVariable("EPIC_ADO_PAT", token);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                AdoConnection.ConnectAsync(new Uri("https://dev.azure.com/example"), CancellationToken.None));
            Assert.Contains("EPIC_ADO_PAT", error.Message);
        }
        finally { Environment.SetEnvironmentVariable("EPIC_ADO_PAT", previous); }
    }
}
