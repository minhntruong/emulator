using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace BenEater;

/// <summary>
/// Hosts a user-supplied HTML page over HTTP and streams the LCD controller's
/// raw command/data writes to it over a WebSocket, so a browser can render
/// the HD44780 just like hd44780-webview.html does.
///
/// The page is served at the root of <see cref="_prefix"/> and opens a
/// WebSocket to "/ws" on the same origin. Each message is JSON shaped like
/// { "op": "batch", "ops": [{ "op": "cmd", "value": 1 }, { "op": "data", "value": 65 }, ...] },
/// matching hd44780-webview.html's host bridge protocol.
/// </summary>
public sealed class LcdWebView : IDisposable
{
    private readonly string _htmlPath;
    private readonly HttpListener _listener;
    private readonly List<WebSocket> _sockets = new();
    private readonly object _lock = new();
    private List<(bool isData, byte value)>? _log;
    private int _sentCount;
    private CancellationTokenSource? _cts;

    public LcdWebView(string htmlPath, string prefix = "http://localhost:8080/")
    {
        _htmlPath = htmlPath;
        _listener = new HttpListener();
        _listener.Prefixes.Add(prefix);
    }

    /// <summary>Starts the HTTP/WebSocket server and opens the page in the default browser.</summary>
    public void Start()
    {
        string url = _listener.Prefixes.First();

        _cts = new CancellationTokenSource();
        try
        {
            _listener.Start();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not start the webview server on {url}: {ex.Message}");
            return;
        }
        _ = AcceptLoopAsync(_cts.Token);

        Console.WriteLine($"LCD webview: {url}");
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not open a browser automatically ({ex.Message}). Open {url} yourself to see the LCD.");
        }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (HttpListenerException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            _ = HandleContextAsync(context, token);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext context, CancellationToken token)
    {
        if (context.Request.IsWebSocketRequest)
        {
            HttpListenerWebSocketContext wsContext = await context.AcceptWebSocketAsync(null);
            WebSocket socket = wsContext.WebSocket;
            lock (_lock) _sockets.Add(socket);
            await SendCurrentAsync(socket);
            await ReceiveUntilClosedAsync(socket, token);
            lock (_lock) _sockets.Remove(socket);
            return;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(_htmlPath);
            context.Response.ContentType = "text/html";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes, token);
        }
        catch (Exception ex)
        {
            context.Response.StatusCode = 500;
            byte[] error = Encoding.UTF8.GetBytes(ex.Message);
            await context.Response.OutputStream.WriteAsync(error, token);
        }
        finally
        {
            context.Response.OutputStream.Close();
        }
    }

    private static async Task ReceiveUntilClosedAsync(WebSocket socket, CancellationToken token)
    {
        var buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
                }
            }
        }
        catch
        {
            // the client went away
        }
    }

    /// <summary>Call after every batch of cycles; sends any writes the LCD has not seen yet.</summary>
    public void Update(Lcd44780 lcd)
    {
        List<(bool isData, byte value)> log = lcd.Log;
        if (log.Count <= _sentCount) return;

        var ops = new object[log.Count - _sentCount];
        for (int i = _sentCount; i < log.Count; i++)
        {
            (bool isData, byte value) = log[i];
            ops[i - _sentCount] = new { op = isData ? "data" : "cmd", value };
        }
        _sentCount = log.Count;
        _log = log;

        _ = BroadcastAsync(JsonSerializer.Serialize(new { op = "batch", ops }));
    }

    private async Task BroadcastAsync(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        WebSocket[] sockets;
        lock (_lock) sockets = _sockets.ToArray();

        foreach (WebSocket socket in sockets)
        {
            if (socket.State != WebSocketState.Open) continue;
            try
            {
                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch
            {
                // ignore connections that broke mid-send
            }
        }
    }

    private async Task SendCurrentAsync(WebSocket socket)
    {
        if (_log is null || _sentCount == 0) return;

        var ops = new object[_sentCount];
        for (int i = 0; i < _sentCount; i++)
        {
            (bool isData, byte value) = _log[i];
            ops[i] = new { op = isData ? "data" : "cmd", value };
        }

        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { op = "batch", ops }));
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        catch
        {
            // ignore
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _listener.Stop(); } catch { /* already stopped */ }
        _listener.Close();
    }
}
