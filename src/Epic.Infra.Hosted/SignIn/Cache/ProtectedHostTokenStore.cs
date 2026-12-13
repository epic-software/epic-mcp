using System.Runtime.Versioning;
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
/// <para>
/// Windows refuses to replace or remove a file that another program has open, and refuses to read one that another
/// program has open alone. Another local Epic that reads the sign-in, or a virus scanner, does that for a moment. So
/// a read, a write and a removal try again a few times after a short wait before they report the sign-in as
/// unavailable.
/// </para>
/// </remarks>
/// <param name="settings">What connects local Epic to the host.</param>
/// <param name="directory">The folder of the files.</param>
/// <param name="clock">Times the short waits before a new attempt on a file that another program has open.</param>
public sealed class ProtectedHostTokenStore(HostSettings settings, string directory, TimeProvider clock) : IHostTokenStore
{
    // At most nine waits of 50 ms: long enough for a reader to finish, short enough for a person to wait for.
    private const int Attempts = 10;
    private static readonly byte[] s_purpose = Encoding.UTF8.GetBytes("Epic.Infra.Hosted.SignIn.Cache.v1");
    private static readonly TimeSpan s_lockWait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_lockPause = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan s_retryPause = TimeSpan.FromMilliseconds(50);
    private readonly string _file = Path.Combine(directory, FileName(settings));

    /// <summary>
    /// Gets the folder that local Epic and its sign-in command use: in the local application data of the person.
    /// </summary>
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic", "hosted");

    /// <inheritdoc/>
    public bool CanProtect => OperatingSystem.IsWindows();

    /// <inheritdoc/>
    public async Task<HostTokens?> ReadAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        byte[]? content = await RetryAsync(ReadFile, cancellationToken).ConfigureAwait(false);
        return content is null ? null : Unprotect(content);
    }

    /// <inheritdoc/>
    public async Task WriteAsync(HostTokens tokens)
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

        byte[] content = Protect(tokens);

        // Written beside the file and moved over it, so a reader never sees half a file. Neither step is cancelled:
        // the tokens that the authorization server issued are kept, or the failure is reported.
        string draft = $"{_file}.{Guid.NewGuid():N}.tmp";
        try
        {
            await RetryAsync(() =>
            {
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(draft, content);
            }, CancellationToken.None).ConfigureAwait(false);
            await RetryAsync(() => File.Move(draft, _file, overwrite: true), CancellationToken.None).ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            // The draft holds the tokens too, so it does not stay behind. If even that fails, a sign-out removes it.
            await DeleteDraftAsync(draft).ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task ClearAsync()
    {
        // Deleting a file in a folder that does not exist fails, and before the first sign-in the folder does not exist.
        if (!Directory.Exists(directory))
        {
            return;
        }

        // A write that ended between its draft and the move left the draft, which holds tokens too. The drafts go first
        // and the sign-in itself goes last: a removal that fails on a draft then reports a sign-in that is still there,
        // and one that removed the sign-in has nothing left that can fail.
        foreach (string draft in await RetryAsync(Drafts, CancellationToken.None).ConfigureAwait(false))
        {
            await RetryAsync(() => Delete(draft), CancellationToken.None).ConfigureAwait(false);
        }

        await RetryAsync(() => Delete(_file), CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        long started = Environment.TickCount64;
        while (true)
        {
            try
            {
                Directory.CreateDirectory(directory);

                // A file that only one process can have open is a lock that every local Epic of this person sees.
                return new FileStream(_file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception held) when (IsInUse(held) && Environment.TickCount64 - started < s_lockWait.TotalMilliseconds)
            {
                // Another holder has the file open. Access is denied while Windows still removes the file that the
                // last holder closed, until every other program that opened it, such as a scanner, closed it too.
                await Task.Delay(s_lockPause, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception held) when (IsInUse(held))
            {
                throw new HostUnavailableException(HostUnavailableReason.KeptSignInUnavailable, held);
            }
        }
    }

    // A file that another program has open is refused as a sharing violation (IOException), and one that is being
    // replaced or removed as access denied. Any other failure of a file is tried again too: it is rare, and the
    // attempts are few.
    private static bool IsInUse(Exception failure) => failure is IOException or UnauthorizedAccessException;

    private async Task<T> RetryAsync<T>(Func<T> attempt, CancellationToken cancellationToken)
    {
        for (int tried = 1; ; tried++)
        {
            try
            {
                return attempt();
            }
            catch (Exception busy) when (IsInUse(busy) && tried < Attempts)
            {
                await Task.Delay(s_retryPause, clock, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception busy) when (IsInUse(busy))
            {
                throw new HostUnavailableException(HostUnavailableReason.KeptSignInUnavailable, busy);
            }
        }
    }

    private async Task RetryAsync(Action attempt, CancellationToken cancellationToken) => await RetryAsync(() =>
    {
        attempt();
        return true;
    }, cancellationToken).ConfigureAwait(false);

    private async Task DeleteDraftAsync(string draft)
    {
        try
        {
            await RetryAsync(() => Delete(draft), CancellationToken.None).ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            // The failure of the write is the one to report. ClearAsync removes the draft later.
        }
    }

    private byte[]? ReadFile()
    {
        try
        {
            return File.ReadAllBytes(_file);
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private string[] Drafts()
    {
        try
        {
            return Directory.GetFiles(directory, Path.GetFileName(_file) + ".*.tmp");
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (DirectoryNotFoundException)
        {
            // The folder is gone, and the file with it.
        }
    }

    [SupportedOSPlatform("windows")]
    private HostTokens? Unprotect(byte[] content)
    {
        byte[]? clear = null;
        try
        {
            clear = ProtectedData.Unprotect(content, s_purpose, DataProtectionScope.CurrentUser);
            HostTokens? tokens = JsonSerializer.Deserialize<HostTokens>(clear);
            return IsForThisHost(tokens) ? tokens : null;
        }
        catch (Exception unreadable) when (unreadable is CryptographicException or JsonException)
        {
            // A damaged file, or one that this person cannot decrypt, is no sign-in. Signing in again replaces it.
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] Protect(HostTokens tokens)
    {
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(tokens);
        try
        {
            return ProtectedData.Protect(clear, s_purpose, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException failure)
        {
            // Without its protection the sign-in is not written at all.
            throw new HostUnavailableException(HostUnavailableReason.KeptSignInUnavailable, failure);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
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
