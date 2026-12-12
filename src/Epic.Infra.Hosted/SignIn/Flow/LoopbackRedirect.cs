using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Epic.Infra.Hosted.SignIn.Flow;

/// <summary>
/// Receives the answer of the sign-in page on this PC (RFC 8252, section 7.3): the browser is sent back to an address
/// on the loopback interface, on a port that is free at this moment.
/// </summary>
/// <remarks>
/// The listener is bound to 127.0.0.1, so no other machine reaches it. Another program or a web page on this PC can:
/// what arrives is therefore untrusted until the caller compared its state with the one it sent. The page that the
/// browser gets back is fixed text and repeats nothing of the request.
/// </remarks>
internal sealed class LoopbackRedirect : IDisposable
{
    private const string CallbackPath = "/callback";
    private const int MaximumRequestBytes = 16 * 1024;
    private const string Page = """
        <!doctype html>
        <html lang="en">
        <head><meta charset="utf-8"><title>Epic sign-in</title></head>
        <body><p>Local Epic received the answer of the sign-in page. You can close this window and return to the terminal.</p></body>
        </html>
        """;
    private static readonly TimeSpan s_connectionTime = TimeSpan.FromSeconds(10);
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    internal LoopbackRedirect()
    {
        _listener.Start();
        Address = new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{CallbackPath}");
    }

    /// <summary>
    /// Gets the address that the sign-in page sends the browser back to.
    /// </summary>
    internal Uri Address { get; }

    /// <summary>
    /// Waits for the browser to come back and gives the parameters it brought.
    /// </summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>The parameters of the answer, by name.</returns>
    internal async Task<IReadOnlyDictionary<string, string>> ReceiveAsync(CancellationToken cancellationToken)
    {
        var received = new TaskCompletionSource<IReadOnlyDictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task accepting = AcceptAsync(received, stop.Token);
        try
        {
            return await received.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await accepting.ConfigureAwait(false);
        }
    }

    public void Dispose() => _listener.Dispose();

    // A browser opens connections that it does not use at once, so each connection is served on its own.
    private async Task AcceptAsync(TaskCompletionSource<IReadOnlyDictionary<string, string>> received, CancellationToken cancellationToken)
    {
        var connections = new List<Task>();
        try
        {
            while (true)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                connections.Add(ServeAsync(client, received, cancellationToken));
            }
        }
        catch (OperationCanceledException)
        {
            // The wait ended.
        }
        catch (SocketException)
        {
            // The listener failed. The caller's wait ends by its own limit.
        }
        finally
        {
            await Task.WhenAll(connections).ConfigureAwait(false);
        }
    }

    private static async Task ServeAsync(TcpClient client, TaskCompletionSource<IReadOnlyDictionary<string, string>> received,
        CancellationToken cancellationToken)
    {
        using (client)
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            limit.CancelAfter(s_connectionTime);
            IReadOnlyDictionary<string, string>? answer = null;
            try
            {
                NetworkStream stream = client.GetStream();
                answer = Answer(await ReadTargetAsync(stream, limit.Token).ConfigureAwait(false));
                await WriteAsync(stream, answer is null ? "404 Not Found" : "200 OK", answer is null ? "" : Page, limit.Token).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is IOException or SocketException or OperationCanceledException)
            {
                // A connection that fails brought no answer, or brought one whose page could not be shown.
            }
            finally
            {
                if (answer is not null)
                {
                    received.TrySetResult(answer);
                }
            }
        }
    }

    // Reads the request line of an HTTP request: "GET /callback?code=... HTTP/1.1".
    private static async Task<string?> ReadTargetAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[MaximumRequestBytes];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            length += read;
            int lineEnd = buffer.AsSpan(0, length).IndexOf("\r\n"u8);
            if (lineEnd >= 0)
            {
                string[] parts = Encoding.ASCII.GetString(buffer, 0, lineEnd).Split(' ');
                return parts is ["GET", string target, _] ? target : null;
            }
        }

        return null;
    }

    private static Dictionary<string, string>? Answer(string? target)
    {
        if (target is null || !target.StartsWith(CallbackPath + "?", StringComparison.Ordinal))
        {
            return null;
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in target[(CallbackPath.Length + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = pair.IndexOf('=', StringComparison.Ordinal);
            string name = Decode(separator < 0 ? pair : pair[..separator]);
            string value = separator < 0 ? "" : Decode(pair[(separator + 1)..]);

            // RFC 6749, section 3.1: a parameter appears once. An answer that repeats one is not an answer.
            if (!parameters.TryAdd(name, value))
            {
                return null;
            }
        }

        return parameters;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    private static async Task WriteAsync(NetworkStream stream, string status, string page, CancellationToken cancellationToken)
    {
        byte[] body = Encoding.UTF8.GetBytes(page);
        string head = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\n"
            + "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
