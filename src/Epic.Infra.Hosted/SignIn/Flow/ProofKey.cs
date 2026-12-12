using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Epic.Infra.Hosted.SignIn.Flow;

/// <summary>
/// The proof key of one sign-in (PKCE, RFC 7636): a secret that stays in this process and the hash of it that the
/// sign-in page receives. Only the process that knows the secret can exchange the code.
/// </summary>
internal sealed class ProofKey
{
    private ProofKey(string verifier) => Verifier = verifier;

    /// <summary>
    /// Gets the secret. It goes to the token endpoint and nowhere else.
    /// </summary>
    internal string Verifier { get; }

    /// <summary>
    /// Gets the S256 hash of the secret, for the request to the sign-in page.
    /// </summary>
    internal string Challenge => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    internal static ProofKey Create() => new(Random());

    /// <summary>
    /// Makes a value that cannot be guessed: 256 random bits in URL-safe characters.
    /// </summary>
    internal static string Random() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
}
