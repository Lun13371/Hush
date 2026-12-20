using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

namespace Hush;

// Runs on the WPF dispatcher. Only the extension can send tab state, never desktop commands.
internal sealed class WebBridge : IDisposable
{
    private const string Origin = "chrome-extension://lepegnbpoccfmagclicgifknlkgdohpo";
    private readonly HttpListener listener = new();
    private readonly SemaphoreSlim writer = new(1);
    private readonly CancellationTokenSource stop = new();
    private WebSocket? socket;
    private readonly int source;
    private long lastSeen;
    private double factor = 1;
    public record Snapshot(int Source, int Tab, bool Other, bool Playing, bool Paused, int Volume, string Title, string Artist, string? Error);
    private Snapshot? latest;
    public Snapshot? State => Environment.TickCount64 - lastSeen < 3500 ? latest : null;
    public string? Error { get; private set; }

    public WebBridge(MusicSource player)
    {
        source = (int)player;
        listener.Prefixes.Add("http://127.0.0.1:39761/hush/");
        try { listener.Start(); _ = ListenAsync(); }
        catch (HttpListenerException ex) { Error = Errors.Report("Порт 39761 недоступен. Закройте другие копии Hush и выберите источник снова.", ex); }
    }

    private async Task ListenAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var context = await listener.GetContextAsync();
                if (!context.Request.IsWebSocketRequest || context.Request.Headers["Origin"] != Origin || socket != null)
                {
                    context.Response.StatusCode = 403;
                    context.Response.Close();
                    continue;
                }
                var client = (await context.AcceptWebSocketAsync(null)).WebSocket;
                if (stop.IsCancellationRequested) { client.Dispose(); return; }
                socket = client;
                _ = ReceiveAsync(client);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or WebSocketException)
            {
                if (stop.IsCancellationRequested) return;
                Error = Errors.Report("Не удалось подключить Chrome. Повтор через секунду.", ex);
                await Task.Delay(1000);
            }
        }
    }

    private async Task ReceiveAsync(WebSocket client)
    {
        try
        {
            await SendAsync("Select");
            var bytes = new byte[16384];
            while (client.State == WebSocketState.Open)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(6000);
                int size = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    if (size == bytes.Length) throw new InvalidDataException("Oversize Chrome message");
                    part = await client.ReceiveAsync(bytes.AsMemory(size), timeout.Token);
                    if (part.MessageType == WebSocketMessageType.Close)
                    {
                        await client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
                        return;
                    }
                    if (part.MessageType != WebSocketMessageType.Text) throw new InvalidDataException("Expected text from Chrome");
                    size += part.Count;
                } while (!part.EndOfMessage);
                var data = JsonSerializer.Deserialize<Snapshot>(bytes.AsSpan(0, size));
                if (data == null || data.Source != source || data.Volume is < -1 or > 100 || data.Title == null || data.Artist == null)
                    throw new InvalidDataException("Invalid player state");
                latest = data;
                lastSeen = Environment.TickCount64;
                Error = null;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or WebSocketException or JsonException or OperationCanceledException or ObjectDisposedException)
        {
            if (!stop.IsCancellationRequested) Error = Errors.Report("Связь с расширением потеряна. Обновите вкладку плеера.", ex);
        }
        finally { latest = null; socket = null; client.Dispose(); }
    }

    public void SetFactor(double level)
    {
        factor = level;
        if (State is { Tab: > 0 }) _ = SendAsync("Level");
    }

    public async Task<bool> SendAsync(string action, int volume = -1)
    {
        var client = socket;
        int tab = State?.Tab ?? 0;
        if (client == null || (action != "Select" && tab <= 0)) return false;
        await writer.WaitAsync();
        try
        {
            if (client != socket || client.State != WebSocketState.Open) return false;
            var packet = JsonSerializer.SerializeToUtf8Bytes(new { source, tab, action, factor, volume });
            using var timeout = new CancellationTokenSource(1500);
            await client.SendAsync(packet.AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            Error = Errors.Report("Не удалось передать команду в Chrome. Обновите вкладку.", ex);
            client.Abort();
            return false;
        }
        finally { writer.Release(); }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Close();
        socket?.Dispose(); // extension restores its tab on disconnect
    }
}
