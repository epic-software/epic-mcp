using Epic.Index;
using Epic.Index.Domain;
using Epic.Modules.Index;
using Epic.Modules.Index.Pairing;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Verifies that an installation that is not connected to a host refuses each operation of the pairing, and stores
/// nothing.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class StandalonePairingTests
{
    private static readonly IndexDestination s_index = PairedPlaces.Index;
    private static readonly Guid s_dossier = new("0d5b1c7e-52f1-4d0a-9d3b-6f1a2b3c4d5e");
    private static readonly Guid s_one = new("11111111-1111-4111-8111-111111111111");

    /// <summary>
    /// A comparison is refused: there is no host to compare with.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Compare_WithoutAHost_IsRefused(CancellationToken cancellationToken) =>
        await RefusesAsync((pairing, _) => pairing.CompareAsync(s_index, null, cancellationToken), cancellationToken);

    /// <summary>
    /// A fetch is refused: there is no host to fetch from.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_WithoutAHost_IsRefused(CancellationToken cancellationToken) =>
        await RefusesAsync((pairing, _) => pairing.FetchAsync(s_index, null, false, cancellationToken), cancellationToken);

    /// <summary>
    /// A plan is refused: there is no host to publish to.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WithoutAHost_IsRefused(CancellationToken cancellationToken) =>
        await RefusesAsync((pairing, _) => pairing.PlanAsync(s_index, null, false, cancellationToken), cancellationToken);

    /// <summary>
    /// A publish is refused before leave is asked, also with a plan that a connected installation computed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_WithoutAHost_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        int asked = 0;

        // Act and assert
        await RefusesAsync((pairing, plan) => pairing.PublishAsync(plan, () => asked++, cancellationToken), cancellationToken);
        await Assert.That(asked).IsEqualTo(0);
    }

    // Calls one operation on a standalone installation over the database that a connected one planned with.
    private static async Task RefusesAsync(Func<IIndexPairing, PublishPlan, Task> call, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        var sut = new IndexPairing(new IndexStorages(places.ThisPc.Operations, connected: null));

        // Act
        Func<Task> act = () => call(sut, plan);

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(error.Message).IsEqualTo(IndexStorages.NotConnected);
        await Assert.That((places.ThisPc.Writes, places.Host.Writes)).IsEqualTo((0, 0));
    }
}
