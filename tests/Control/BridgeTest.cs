using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Hush;

internal static class BridgeTest
{
    public static async Task Run()
    {
        using var bridge = new WebBridge(MusicSource.SpotifyWeb);
        using var client = new ClientWebSocket();
        client.Options.SetRequestHeader("Origin", "chrome-extension://lepegnbpoccfmagclicgifknlkgdohpo");
        await client.ConnectAsync(new Uri("ws://127.0.0.1:39761/hush/"), CancellationToken.None);
        await Receive(client); // Select
        await Send(client, new { Source = 2, Tab = 42, Other = false, Playing = true, Paused = false, Volume = 80, Title = "Song", Artist = "Artist", Error = (string?)null });
        await Task.Delay(30);
        var state = bridge.State;
        ProgramCheck(state?.Tab == 42 && state.Volume == 80, "web state accepted");
        bridge.SetFactor(.25);
        var level = await Receive(client);
        ProgramCheck(level.GetProperty("action").GetString() == "Level", "duck level command sent");
        await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "test", CancellationToken.None);
    }

    private static async Task Send(ClientWebSocket socket, object item)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(item);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }
    private static async Task<JsonElement> Receive(ClientWebSocket socket)
    {
        byte[] bytes = new byte[4096];
        var result = await socket.ReceiveAsync(bytes, CancellationToken.None);
        return JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan(0, result.Count));
    }
    private static void ProgramCheck(bool condition, string text)
    {
        if (!condition) throw new InvalidOperationException("FAIL " + text);
        Console.WriteLine("  ok   " + text);
    }
}
