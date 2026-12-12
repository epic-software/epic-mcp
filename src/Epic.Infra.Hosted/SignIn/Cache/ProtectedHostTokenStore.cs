using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;

namespace Epic.Infra.Hosted.SignIn.Cache;

/// <summary>
/// Keeps the sign-in for one host in a file that the operating system encrypts for the current user.
/// </summary>
/// <remarks>
/// <para>
/// On Windows the file is protected with the data protection of the user account (DPAPI): another account on the PC
/// and a copy of the file on another PC cannot read it. A program that runs as the same person can, as it can read
/// everything else of that person. On other operating systems this store protects nothing yet and refuses to write.
/// </para>
/// <para>
/// One file belongs to one host and one client ID. A sign-in for one host is never returned for another, so changing
/// the configured address cannot send a token to the new address.
/// </para>
/// </remarks>
/// <param name="settings">What connects local Epic to the host.</param>
/// <param name="directory">The folder of the files.</param>
public sealed class ProtectedHostTokenStore(HostSettings settings, string directory) : IHostTokenStore
{
    private static readonly byte[] s_purpose = Encoding.UTF8.GetBytes("Epic.Infra.Hosted.SignIn.Cache.v1");
    private static readonly TimeSpan s_lockWait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_lockPause = TimeSpan.FromMilliseconds(50);
    private readonly string _file = Path.Combine(directory, FileName(settings));

    /// <summary>
    /// Gets the folder that local Epic and its sign-in command use: in the local application data of the person.
    /// </summary>
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic", "hosted");

    /// <inheritdoc/>
    public bool CanProtect => OperatingSystem.IsWindows();

    /// <inheritdoc/>
    public HostTokens? Read()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(_file))
        {
            return null;
        }

        byte[]? clear = null;
        try
        {
            clear = ProtectedData.Unprotect(File.ReadAllBytes(_file), s_purpose, DataProtectionScope.CurrentUser);
            HostTokens? tokens = JsonSerializer.Deserialize<HostTokens>(clear);
            return IsForThisHost(tokens) ? tokens : null;
        }
        catch (Exception unreadable) when (unreadable is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        {
            // A file that this person cannot read, or that is damaged, is no sign-in. Signing in again replaces it.
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    /// <inheritdoc/>
    public void Write(HostTokens tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        if (!OperatingSystem.IsWindows())
        {
            throw new HostSignInException("Local Epic cannot protect a sign-in on this operating system yet, so it stores none. "
                + "Connected mode works on Windows for now.");
        }

        if (!IsForThisHost(tokens))
        {
            throw new ArgumentException("The sign-in belongs to another host or client.", nameof(tokens));
        }

        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(tokens);
        try
        {
            Directory.CreateDirectory(directory);

            // Written beside the file and moved over it, so a reader never sees half a file.
            string draft = $"{_file}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(draft, ProtectedData.Protect(clear, s_purpose, DataProtectionScope.CurrentUser));
            File.Move(draft, _file, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    /// <inheritdoc/>
    public void Clear()
    {
        // Deleting a file in a folder that does not exist fails, and before the first sign-in the folder does not exist.
        if (File.Exists(_file))
        {
            File.Delete(_file);
        }
    }

    /// <inheritdoc/>
    public async Task<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        long started = Environment.TickCount64;
        while (true)
        {
            try
            {
                // A file that only one process can have open is a lock that every local Epic of this person sees.
                return new FileStream(_file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) when (Environment.TickCount64 - started < s_lockWait.TotalMilliseconds)
            {
                await Task.Delay(s_lockPause, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException held)
            {
                throw new HostUnavailableException(HostUnavailableReason.SignInUnavailable, held);
            }
        }
    }

    private bool IsForThisHost(HostTokens? tokens) => tokens is { AccessToken.Length: > 0, TokenEndpoint: not null }
        && string.Equals(tokens.Host, settings.Address.ToString(), StringComparison.Ordinal)
        && string.Equals(tokens.ClientId, settings.ClientId, StringComparison.Ordinal)
        && tokens.TokenEndpoint.IsAbsoluteUri && tokens.TokenEndpoint.Scheme == Uri.UriSchemeHttps;

    // The name says nothing about the host. It only keeps the sign-ins of different hosts and clients apart.
    private static string FileName(HostSettings settings) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{settings.Address}\n{settings.ClientId}")).AsSpan(0, 16)) + ".signin";
}
