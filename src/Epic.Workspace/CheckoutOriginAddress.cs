namespace Epic.Workspace;

/// <summary>
/// Recognizes origin addresses Workspace can compare and retain without using credentials or network paths.
/// </summary>
internal static class CheckoutOriginAddress
{
    /// <summary>
    /// Accepts a credential-free HTTPS origin or a local file origin.
    /// </summary>
    internal static Uri? Parse(string? origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out Uri? address)
        && (address.Scheme == Uri.UriSchemeHttps && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0
            || address.IsFile && !address.IsUnc)
                ? address : null;
}
