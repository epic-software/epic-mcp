using System.Globalization;

namespace Epic.Requests;

/// <summary>
/// Builds the addresses that the contracts of request types are read by.
/// </summary>
/// <remarks>
/// A model takes every other address from a result. A contract address is the one it builds itself, from the type
/// and the version, so the form is fixed here for every module.
/// </remarks>
public static class ContractAddress
{
    /// <summary>
    /// What every contract address starts with.
    /// </summary>
    public const string Prefix = "epic://contracts/";

    /// <summary>
    /// The form of the address of one contract, as a description shows it to a model.
    /// </summary>
    public const string Template = Prefix + "{type}/{version}";

    /// <summary>
    /// Gets the address of the contract of one version of a request type.
    /// </summary>
    /// <param name="type">Name of the request type.</param>
    /// <param name="version">Version of the contract.</param>
    /// <returns>The address, such as <c>epic://contracts/index.add_document/1</c>.</returns>
    public static string Of(string type, int version) =>
        string.Create(CultureInfo.InvariantCulture, $"{Prefix}{type}/{version}");

    /// <summary>
    /// Gets the address of the list of request types of a module in this installation.
    /// </summary>
    /// <param name="module">Name of the module, which every request type of it starts with.</param>
    /// <returns>The address, such as <c>epic://contracts/index</c>.</returns>
    public static string OfCatalogue(string module) => Prefix + module;

    /// <summary>
    /// Tells whether an address has the form of a contract address.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>True when the address starts as a contract address does.</returns>
    public static bool IsContractAddress(string? address) =>
        address is not null && address.StartsWith(Prefix, StringComparison.Ordinal);
}
