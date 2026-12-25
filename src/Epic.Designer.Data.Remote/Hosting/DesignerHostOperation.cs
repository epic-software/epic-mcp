using Epic.Designer.Contracts;
using Epic.Infra.Hosted.SignIn;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Holds the requests of one Designer operation to the sign-in that its first request was sent as.
/// </summary>
internal sealed class DesignerHostOperation : IDesignerHostOperation
{
    /// <inheritdoc />
    public IDisposable? Begin() => SignInScope.BeginIfNeeded();
}
