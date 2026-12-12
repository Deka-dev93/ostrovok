using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Ostrovok;

internal static class Updates
{
    const string Repo = "Deka-dev93/ostrovok";
    const string Asset = "Ostrovok.exe";
    static readonly Version Current = Version.Parse(typeof(App).Assembly.GetName().Version.ToString(3));
    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };
    record Release(Version Version, Uri Url, long Size, string Digest);
    static Release next;
    static bool busy;
    static string pending;
    public static void Cleanup()
    {
        if (pending != null) try { File.Delete(pending); } catch { }
    }
    static string status = "Стабильные версии с GitHub";
    static event Action Changed;
    public static string Available => next?.Version.ToString();

    static Updates() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("Ostrovok/" + Current);

    public static async Task Watch()
    {
        await Task.Delay(9000);
        while (true)
        {
            await Check();
            await Task.Delay(TimeSpan.FromHours(12));
        }
    }

    static Release Parse(JsonElement data)
    {
        if (data.GetProperty("draft").GetBoolean() || data.GetProperty("prerelease").GetBoolean()) return null;
        var tag = data.GetProperty("tag_name").GetString();
        if (!Regex.IsMatch(tag, @"^v?\d+\.\d+\.\d+$")) throw new InvalidDataException();
        var version = Version.Parse(tag.TrimStart('v'));
        if (version <= Current) return null;
        var file = data.GetProperty("assets").EnumerateArray().Single(x => x.GetProperty("name").GetString() == Asset);
        var digest = file.GetProperty("digest").GetString();
        var size = file.GetProperty("size").GetInt64();
        var url = "https://github.com/" + Repo + "/releases/download/" + tag + "/" + Asset;
        if (size <= 0 || size > 600_000_000 || file.GetProperty("browser_download_url").GetString() != url ||
            !Regex.IsMatch(digest ?? "", "^sha256:[0-9a-f]{64}$")) throw new InvalidDataException();
        return new(version, new Uri(url), size, digest[7..]);
    }

    static async Task Check()
    {
        if (busy) return;
        busy = true;
        status = "Проверка GitHub…"; Changed?.Invoke();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var json = JsonDocument.Parse(await Client.GetStringAsync(
                "https://api.github.com/repos/" + Repo + "/releases/latest", timeout.Token));
            var previous = Available;
            next = Parse(json.RootElement);
            status = next == null ? "Установлена последняя версия" : "Доступна версия " + Available;
            if (next != null && previous != Available)
                Hub.Notices.Push("Островок", status, "Настройки → Общие → Обновить");
        }
        catch (Exception ex)
        {
            AppSettings.Log("Update check: " + ex.Message);
            status = "Не удалось проверить релиз. Повторите позже.";
        }
        finally { busy = false; Changed?.Invoke(); }
    }

    static async Task Download(Release r, string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var ct = timeout.Token;
        using var response = await Client.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Delete, 131072, true);
        byte[] buffer = new byte[131072];
        int n, last = -1;
        while ((n = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (output.Position + n > r.Size) throw new InvalidDataException();
            await output.WriteAsync(buffer.AsMemory(0,n), ct);
            int pct = (int)(100 * output.Position / r.Size);
            if (pct != last) { last = pct; status = $"Загрузка {pct}%"; Changed?.Invoke(); }
        }
        if (output.Position != r.Size) throw new InvalidDataException();
    }

    static async Task Install()
    {
        if (busy || next == null) return;
        var target = Environment.ProcessPath;
        if (Path.GetFileName(target).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        { status = "Запустите приложение из EXE."; Changed?.Invoke(); return; }
        string stage = target + "." + Guid.NewGuid().ToString("N") + ".part";
        busy = true;
        status = "Подготовка загрузки…"; Changed?.Invoke();
        try
        {
            pending = stage;
            await Download(next, stage);
            status = "Проверка SHA-256…"; Changed?.Invoke();
            using var source = new StreamReader(typeof(App).Assembly.GetManifestResourceStream("Ostrovok.InstallUpdate.ps1"));
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true
            };
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", source.ReadToEnd() }) start.ArgumentList.Add(arg);
            start.Environment["RELEASE_PID"] = Environment.ProcessId.ToString();
            start.Environment["RELEASE_TARGET"] = target;
            start.Environment["RELEASE_STAGE"] = stage;
            start.Environment["RELEASE_SHA"] = next.Digest;
            using var child = Process.Start(start);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            if (await child.StandardOutput.ReadLineAsync(timeout.Token) != "READY")
                throw new InvalidDataException("Update integrity check failed");
            AppSettings.Current.Save();
            child.StandardInput.WriteLine("INSTALL");
            child.StandardInput.Close();
            pending = null;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            try { File.Delete(stage); } catch { }
            AppSettings.Log("Update install: " + ex.Message);
            status = ex is UnauthorizedAccessException ? "Нет прав на запись в папку приложения" : "Установка не удалась. Повторите позже.";
            next = null; busy = false; Changed?.Invoke();
        }
    }

    public static FrameworkElement Card()
    {
        var row = new DockPanel();
        var button = UI.Btn("", async () => { if (next == null) await Check(); else await Install(); }, true);
        button.Padding = new Thickness(12, 8, 12, 8);
        DockPanel.SetDock(button, Dock.Right); row.Children.Add(button);
        var info = new StackPanel();
        info.Children.Add(UI.Text("Островок  " + Current, 14, true));
        var detail = UI.Text("", 12, false, true);
        detail.TextWrapping = TextWrapping.Wrap;
        info.Children.Add(detail); row.Children.Add(info);
        void Refresh()
        {
            detail.Text = status;
            button.IsEnabled = !busy;
            button.Content = next != null ? "Обновить до " + Available : "Проверить обновления";
        }
        row.Loaded += (_,_) => { Changed += Refresh; Refresh(); };
        row.Unloaded += (_,_) => Changed -= Refresh;
        Refresh();
        return UI.Card(row);
    }
}
