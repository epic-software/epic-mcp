using System.Reflection;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Passes every call of a port on to an implementation of it, and notes the name of the call with the token it was given.
/// </summary>
/// <typeparam name="T">The interface of the port.</typeparam>
/// <remarks>
/// A proxy and not a hand-written decorator, so a port that gains a member needs no change here. A call without a token
/// is noted with <see cref="CancellationToken.None"/>.
/// </remarks>
public class TokenRecordingProxy<T> : DispatchProxy where T : class
{
    private T? _inner;
    private List<(string Call, CancellationToken Token)>? _calls;

    /// <summary>
    /// Wraps an implementation of the port.
    /// </summary>
    /// <param name="inner">The implementation that answers every call.</param>
    /// <param name="calls">Where each call is noted, as the name of the port without its leading I, a dot and the name of the member.</param>
    /// <returns>The port that notes its calls.</returns>
    internal static T Wrap(T inner, List<(string Call, CancellationToken Token)> calls)
    {
        T port = Create<T, TokenRecordingProxy<T>>();
        var proxy = (TokenRecordingProxy<T>)(object)port;
        proxy._inner = inner;
        proxy._calls = calls;
        return port;
    }

    /// <inheritdoc/>
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        CancellationToken token = args?.OfType<CancellationToken>().FirstOrDefault() ?? CancellationToken.None;
        _calls!.Add(($"{typeof(T).Name[1..]}.{targetMethod.Name}", token));
        try
        {
            return targetMethod.Invoke(_inner, args);
        }
        catch (TargetInvocationException invocation) when (invocation.InnerException is not null)
        {
            throw invocation.InnerException;
        }
    }
}
