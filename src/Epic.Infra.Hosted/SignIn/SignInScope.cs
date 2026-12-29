using Epic.Infra.Hosted.Http;

namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// Holds every request of one operation to the sign-in that its first request was sent as.
/// </summary>
/// <remarks>
/// <para>
/// A request belongs to one sign-in by itself. An operation of several requests, such as a publish that asks the person
/// in between, lasts long enough for somebody to sign in again on this PC. Without this scope its later requests would
/// go out as the new person, who started nothing. Within it, such a request is not sent, and the caller learns that the
/// sign-in changed (<see cref="HostUnavailableReason.SignInChanged"/>).
/// </para>
/// <para>
/// The scope follows the asynchronous flow of its caller, so the code that sends the requests takes no argument for it.
/// A request outside every scope is held to nothing but its own sign-in. Scopes can be nested: the innermost counts.
/// A scope ends with the call of its caller. An operation that goes on in a later call, such as a publish whose client
/// calls again with the answer of the person, compares <see cref="SentAs"/> of the two calls itself.
/// Safe for requests that run at the same time within one operation.
/// </para>
/// </remarks>
public sealed class SignInScope : IDisposable
{
    private static readonly AsyncLocal<SignInScope?> s_current = new();

    private readonly SignInScope? _outer;
    private readonly Lock _gate = new();
    private HostAccess? _first;

    private SignInScope(SignInScope? outer) => _outer = outer;

    /// <summary>
    /// Starts a scope for the operation that the caller carries out.
    /// </summary>
    /// <returns>The scope, which ends when it is disposed.</returns>
    public static SignInScope Begin()
    {
        var scope = new SignInScope(s_current.Value);
        s_current.Value = scope;
        return scope;
    }

    /// <summary>
    /// Keeps the requests of an operation together when no larger operation has bound the sign-in.
    /// </summary>
    /// <returns>The scope, which ends when it is disposed, or <see langword="null"/> inside another scope.</returns>
    public static SignInScope? BeginIfNeeded() => s_current.Value is null ? Begin() : null;

    /// <summary>
    /// Gets the name of the sign-in that the operation in progress sends its requests as, or <see langword="null"/> when
    /// it has sent none yet, when that sign-in has no name, and outside every scope.
    /// </summary>
    /// <remarks>
    /// An operation that the person carries on later, in another scope, can hold on to this name and compare it then.
    /// The name is no secret. It is another one after the same person signed in again.
    /// </remarks>
    public static string? SentAs => s_current.Value?.First;

    private string? First
    {
        get
        {
            lock (_gate)
            {
                return _first?.SignIn;
            }
        }
    }

    /// <summary>
    /// Lets a request through that is about to be sent with an access.
    /// </summary>
    /// <param name="access">The access that the request would be sent with.</param>
    /// <exception cref="HostUnavailableException">
    /// An earlier request of the operation was sent as another sign-in. The reason is
    /// <see cref="HostUnavailableReason.SignInChanged"/>, and the request is not sent.
    /// </exception>
    internal static void Require(HostAccess access) => s_current.Value?.RequireSame(access, bind: true);

    /// <summary>
    /// Checks the current credential before a proactive renewal without binding an operation that has sent nothing.
    /// </summary>
    internal static void CheckBoundIdentity(HostAccess access) => s_current.Value?.RequireSame(access, bind: false);

    /// <summary>
    /// Keeps an unnamed sign-in bound across a renewal performed under the kept-sign-in lock.
    /// </summary>
    internal static void RecordRenewal(HostAccess prior, HostAccess renewed)
    {
        if (prior.SignIn is null && s_current.Value is { } scope)
        {
            lock (scope._gate)
            {
                if (scope._first?.IsSameSignIn(prior.Token, prior.SignIn) is true)
                {
                    scope._first = renewed;
                }
            }
        }
    }

    /// <summary>
    /// Ends the scope. What follows in the same flow belongs to the scope around it, if there is one.
    /// </summary>
    public void Dispose() => s_current.Value = _outer;

    private void RequireSame(HostAccess access, bool bind)
    {
        lock (_gate)
        {
            if (bind)
            {
                _first ??= access;
            }

            if (_first is { } first && !first.IsSameSignIn(access.Token, access.SignIn))
            {
                throw new HostUnavailableException(HostUnavailableReason.SignInChanged);
            }
        }
    }
}
