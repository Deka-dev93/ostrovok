using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Windows;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Ostrovok.Services;

internal sealed class MusicBridge
{
    internal record Track(string Title, string Artist, string Cover, bool Playing,
                          double Duration, double Position, double Rate, string Source);
    const string Origin = "chrome-extension://cehaohgkbljdijlfjmpnfdfhikddjmaj";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly SemaphoreSlim _lifecycle = new(1);
    readonly SemaphoreSlim _write = new(1);
    WebApplication _app;
    WebSocket _socket;
    volatile bool _enabled;
    volatile string _source;
    public void Use(string source)
    {
        _source = source;
        Enable(true);
        Command("select");
    }
    public string Status { get; private set; } = "";
    public event Action<Track> Received;

    public async void Enable(bool value)
    {
        _enabled = value;
        await _lifecycle.WaitAsync();
        try
        {
            if (!_enabled)
            {
                Interlocked.Exchange(ref _socket, null)?.Abort();
                var old = _app;
                _app = null;
                if (old != null) { await old.StopAsync(TimeSpan.FromSeconds(2)); await old.DisposeAsync(); }
                return;
            }
            if (_app != null) return;
            Status = "Ожидаю вкладку с музыкой";
            var b = WebApplication.CreateSlimBuilder(Array.Empty<string>());
            b.Logging.ClearProviders();
            b.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback,39761));
            var app = b.Build();
            app.UseWebSockets();
            app.MapGet("/music", (RequestDelegate)Handle);
            try { await app.StartAsync(); _app = app; }
            catch { await app.DisposeAsync(); throw; }
        }
        catch (Exception ex)
        {
            Status = "Не удалось подключиться. Повторите выбор";
            AppSettings.Log("Music bridge: " + ex.Message);
        }
        finally { _lifecycle.Release(); }
    }

    async Task Handle(HttpContext context)
    {
        if (!_enabled || context.Request.Host.Value != "127.0.0.1:39761" ||
            context.Request.Headers.Origin.ToString() != Origin || !context.WebSockets.IsWebSocketRequest)
        { context.Response.StatusCode = 403; return; }
        using var ws = await context.WebSockets.AcceptWebSocketAsync();
        if (Interlocked.CompareExchange(ref _socket,ws,null) != null) { ws.Abort(); return; }
        try
        {
            Command("select");
            var buf = new byte[16384];
            while (_enabled && ws.State == WebSocketState.Open)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
                timeout.CancelAfter(TimeSpan.FromSeconds(70));
                int n = 0;
                ValueWebSocketReceiveResult result;
                do
                {
                    if (n == buf.Length) return;
                    result = await ws.ReceiveAsync(buf.AsMemory(n),timeout.Token);
                    if (result.MessageType != WebSocketMessageType.Text) return;
                    n += result.Count;
                } while (!result.EndOfMessage);
                var data = JsonSerializer.Deserialize<Track>(buf.AsSpan(0,n),Json);
                if (data == null || data.Duration is < 0 or > 604800 || data.Position is < 0 or > 604800) continue;
                await Application.Current.Dispatcher.InvokeAsync(() => {
                    if (_socket != ws || !_enabled) return;
                    Status = "Откройте трек в выбранной вкладке";
                    Received?.Invoke(data);
                });
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or JsonException or IOException) { }
        finally
        {
            if (Interlocked.CompareExchange(ref _socket,null,ws) == ws && Application.Current != null)
                Application.Current.Dispatcher.BeginInvoke(new Action(() => {
                    if (_socket != null || !_enabled) return;
                    Status = "Ожидаю вкладку с музыкой";
                    Received?.Invoke(null);
                }));
        }
    }

    public async void Command(string action, double seconds = 0)
    {
        var source = _source;
        var ws = _socket;
        if (ws == null) return;
        await _write.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(2500);
            if (ws == _socket && ws.State == WebSocketState.Open)
                await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new {action,seconds,source}).AsMemory(),
                    WebSocketMessageType.Text,true,timeout.Token);
        }
        catch (Exception ex) { AppSettings.Log("Music command: " + ex.Message); }
        finally { _write.Release(); }
    }

    public static void ShowFolder()
    {
        try
        {
            string dir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "Ostrovok-Chrome");
            Directory.CreateDirectory(dir);
            foreach (var name in new[] {"manifest.json","worker.js","player.js"})
            {
                using var src = typeof(MusicBridge).Assembly.GetManifestResourceStream("Chrome."+name);
                using var file = File.Create(Path.Combine(dir,name));
                src.CopyTo(file);
            }
            Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});
        }
        catch (Exception ex)
        {
            AppSettings.Log("Music extension: "+ex.Message);
            MessageBox.Show("Сохраните Островок в доступной для записи папке и повторите попытку.", "Островок");
        }
    }
}
