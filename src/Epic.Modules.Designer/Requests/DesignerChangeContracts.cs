using System.Text.Json.Nodes;
using Epic.Designer.Requests;
using Epic.Requests;

namespace Epic.Modules.Designer.Requests;

/// <summary>
/// Reads the contracts of the request types of <c>designer_change</c> for <c>designer_read</c>: the list at
/// <c>epic://contracts/designer</c> and one contract at <c>epic://contracts/designer.{intent}/{version}</c>.
/// </summary>
/// <remarks>
/// The texts are those that <c>index_read</c> answers for Index, written by <see cref="RequestContracts"/> from the
/// registry of the installation. Every result of <c>designer_read</c> leads with the address that was read, so a
/// contract gets it in front; the list already has it. They are the contracts of the pipeline that
/// <c>designer_change</c> runs, so they are the same whichever storage a read names.
/// </remarks>
/// <param name="pipeline">The pipeline of the installation, whose registry holds the request types it offers.</param>
internal sealed class DesignerChangeContracts(RequestPipeline<DesignerRequestOperations> pipeline)
{
    private const string AddressMember = "address";

    /// <summary>
    /// Reads what a contract address names in this installation.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>
    /// The list or the contract as JSON, or <see langword="null"/> when the installation offers nothing at that
    /// address, also for a type that its kind does not offer.
    /// </returns>
    internal JsonObject? Read(string address)
    {
        if (RequestContracts.Read(pipeline.Registry, DesignerRequestTools.ChangeName, address) is not { } text)
        {
            return null;
        }

        JsonObject result = JsonNode.Parse(text)!.AsObject();
        if (!result.ContainsKey(AddressMember))
        {
            result.Insert(0, AddressMember, address);
        }

        return result;
    }
}
