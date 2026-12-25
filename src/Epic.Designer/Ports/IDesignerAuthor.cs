using Epic.Requests;

namespace Epic.Designer;

/// <summary>
/// Names the person who records evidence on an installation that several people share.
/// </summary>
/// <remarks>
/// The host supplies the person from its own sign-in. A request states no author, so what a PC calls its account never
/// becomes one. An installation that registers no implementation records the asker of the request, which the HTTP
/// route takes from the sign-in.
/// </remarks>
public interface IDesignerAuthor
{
    /// <summary>
    /// Names the person behind a request, as readers of the evidence see it.
    /// </summary>
    /// <param name="origin">The door of the request and its asker.</param>
    /// <returns>The person, or null when nobody is signed in. The request is then refused.</returns>
    string? PersonBehind(RequestOrigin origin);
}
