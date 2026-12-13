using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Ostrovok.Services;

/// <summary>Любой плеер из системного медиа-центра Windows (SMTC): Spotify, Яндекс Музыка, браузеры, AIMP...</summary>
public class MediaService
{
    GlobalSystemMediaTransportControlsSessionManager _mgr;
    GlobalSystemMediaTransportControlsSession _session;

    public string Title = "", Artist = "", Album = "", Player = "";
    public bool IsPlaying;
    public TimeSpan Position, Duration;
    public BitmapImage Cover;
    public bool HasSession => (WebPlayer || _session != null) && !string.IsNullOrEmpty(Title);

    DateTime _posStamp = DateTime.UtcNow;
    public event Action Changed;
    public event Action TrackChanged;

    const string Browser = "@youtube-music";
    readonly MusicBridge _bridge = new();
    readonly System.Windows.Threading.Dispatcher _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    string _mode = "";
    bool _multiple;
    double _rate = 1;
    string _coverUrl = "";
    public bool WebPlayer => _mode is Browser or "@spotify" or "@yandex";
    public bool IsWeb(string id) => _mode == id;
    string WebName => _mode switch { "@spotify"=>"Spotify", "@yandex"=>"Яндекс Музыка", _=>"YouTube Music" };
    public bool Automatic => _mode.Length == 0;
    public string SourceLabel => WebPlayer ? WebName : Automatic ? "Авто · Windows" : Friendly(_mode);
    public string Waiting => WebPlayer ? _bridge.Status : Automatic ? "Ничего не играет" :
        _multiple ? "Выберите плеер заново" : "Ожидаю " + SourceLabel;
    public record Source(string Name, string Detail, bool Selected, Action Choose);
    public event Action SourcesChanged;

    static string Friendly(string id)
    {
        if (id.Contains("Spotify",StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (id.Contains("Chrome",StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (id.Replace(".","").Replace(" ","").Contains("YandexMusic",StringComparison.OrdinalIgnoreCase)) return "Яндекс Музыка";
        return id.Split('!')[0].Replace(".exe","",StringComparison.OrdinalIgnoreCase);
    }

    public async Task InitAsync()
    {
        _mode = Hub.S.MusicSource ?? "";
        _multiple = Hub.S.MusicSessionOnly;
        _bridge.Received += BrowserTrack;
        if (WebPlayer) _bridge.Use(_mode);
        try
        {
            _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _mgr.CurrentSessionChanged += (_, _) => _ui.BeginInvoke(new Action(() => { if (Automatic) Resolve(); }));
            _mgr.SessionsChanged += (_, _) => _ui.BeginInvoke(new Action(() => { Resolve(); SourcesChanged?.Invoke(); }));
            Resolve();
        }
        catch (Exception ex) { AppSettings.Log("SMTC init: " + ex.Message); }
    }

    GlobalSystemMediaTransportControlsSession[] Sessions()
    {
        try { return _mgr?.GetSessions().ToArray() ?? Array.Empty<GlobalSystemMediaTransportControlsSession>(); }
        catch { return Array.Empty<GlobalSystemMediaTransportControlsSession>(); }
    }

    public void Auto() => Select("",null,false);
    public void SelectMusic(string id) => Select(id,null,false);

    public async Task<Source[]> Sources()
    {
        var list = Sessions();
        return await Task.WhenAll(list.Select(async session => {
            try
            {
                string id = session.SourceAppUserModelId;
                var meta = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
                string detail = string.Join(" — ",new[]{meta.Artist,meta.Title}.Where(x=>!string.IsNullOrWhiteSpace(x)));
                bool multi = list.Count(x=>x.SourceAppUserModelId==id)>1;
                return new Source(Friendly(id), detail, !Automatic && _session == session,
                    () => Select(id,session,multi));
            }
            catch { return null; }
        }));
    }

    void Select(string mode, GlobalSystemMediaTransportControlsSession chosen, bool multiple)
    {
        bool wasBrowser = WebPlayer;
        bool switching = mode != _mode;
        _mode = Hub.S.MusicSource = mode;
        _multiple = Hub.S.MusicSessionOnly = multiple;
        Hub.S.Save();
        if (wasBrowser && !WebPlayer) { _bridge.Enable(false); Attach(null,true); }
        if (WebPlayer)
        {
            if (switching) Attach(null,true);
            _bridge.Use(_mode);
        }
        else if (chosen != null) Attach(chosen,true);
        else Resolve();
        Changed?.Invoke();
    }

    void Resolve()
    {
        if (WebPlayer) return;
        try
        {
            if (Automatic) { Attach(_mgr?.GetCurrentSession()); return; }
            var matches = Sessions().Where(x=>x.SourceAppUserModelId==_mode).ToArray();
            if (matches.Length > 1 && !_multiple)
            {
                _multiple = Hub.S.MusicSessionOnly = true;
                Hub.S.Save();
            }
            if (_session != null && matches.Contains(_session)) return;
            Attach(!_multiple && matches.Length == 1 ? matches[0] : null);
        }
        catch (Exception ex) { AppSettings.Log("SMTC resolve: "+ex.Message); }
    }

    void Attach(GlobalSystemMediaTransportControlsSession next, bool force=false)
    {
        if (!force && next == _session) return;
        var old = _session;
        _session = next;
        try
        {
            if (old != null)
            {
                old.MediaPropertiesChanged -= OnProps;
                old.PlaybackInfoChanged -= OnPlayback;
                old.TimelinePropertiesChanged -= OnTimeline;
            }
        }
        catch { }
        Interlocked.Increment(ref _artRequest);
        Title = Artist = Album = Player = _coverUrl = "";
        Cover = null; IsPlaying = false; Position = Duration = TimeSpan.Zero; _rate=1;
        TrackChanged?.Invoke(); Changed?.Invoke();
        if (next == null) return;
        try
        {
            Player = Friendly(next.SourceAppUserModelId ?? "");
            next.MediaPropertiesChanged += OnProps;
            next.PlaybackInfoChanged += OnPlayback;
            next.TimelinePropertiesChanged += OnTimeline;
            OnPlayback(next,null); OnTimeline(next,null); OnProps(next,null);
        }
        catch (Exception ex) { AppSettings.Log("SMTC attach: "+ex.Message); }
    }

    static readonly System.Net.Http.HttpClient Art = new(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false, UseCookies=false })
        { Timeout=TimeSpan.FromSeconds(6), MaxResponseContentBufferSize=2_000_000 };

    async void BrowserTrack(MusicBridge.Track data)
    {
        if (!WebPlayer || data != null && (data.Source ?? Browser) != _mode) return;
        string title = data?.Title ?? "", artist = data?.Artist ?? "";
        bool changed = title != Title || artist != Artist;
        Player = WebName;
        Title = title; Artist = artist;
        IsPlaying = data?.Playing == true && Title.Length > 0;
        Position = TimeSpan.FromSeconds(data?.Position ?? 0);
        Duration = TimeSpan.FromSeconds(data?.Duration ?? 0);
        _rate = Math.Clamp(data?.Rate ?? 1, .1, 16);
        _posStamp = DateTime.UtcNow;
        string url = data?.Cover ?? "";
        bool refresh = url != _coverUrl || changed;
        if (refresh) { _coverUrl = url; Cover = null; }
        if (changed) TrackChanged?.Invoke();
        Changed?.Invoke();
        if (!refresh) return;
        int request = Interlocked.Increment(ref _artRequest);
        if (!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme!="https" || !uri.IsDefaultPort ||
            !new[]{".ytimg.com",".googleusercontent.com",".ggpht.com",".scdn.co",".spotifycdn.com",".yandex.net",".yandex.ru"}.Any(s=>uri.Host.EndsWith(s,StringComparison.OrdinalIgnoreCase))) return;
        try
        {
            byte[] bytes = await Art.GetByteArrayAsync(uri);
            if (!WebPlayer || request!=_artRequest) return;
            using var stream = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream; bmp.DecodePixelWidth = 256; bmp.EndInit(); bmp.Freeze();
            Cover = bmp;
            Changed?.Invoke();
        }
        catch { }
    }

    int _artRequest;

    async void OnProps(GlobalSystemMediaTransportControlsSession s, object a)
    {
        if (!_ui.CheckAccess()) { _ui.BeginInvoke(new Action(()=>OnProps(s,a))); return; }
        if (WebPlayer || s != _session) return;
        try
        {
            var session = _session;
            if (session == null || (s != null && s != session)) return;
            int request = Interlocked.Increment(ref _artRequest);
            var p = await session.TryGetMediaPropertiesAsync();
            var cover = await LoadThumb(p.Thumbnail);
            if (session != _session || request != Volatile.Read(ref _artRequest)) return;
            bool changed = p.Title != Title || p.Artist != Artist;
            Title = p.Title ?? ""; Artist = p.Artist ?? ""; Album = p.AlbumTitle ?? "";
            Cover = cover;
            Changed?.Invoke();
            if (changed) TrackChanged?.Invoke();
        }
        catch (Exception ex) { AppSettings.Log("SMTC props: " + ex.Message); }
    }

    void OnPlayback(GlobalSystemMediaTransportControlsSession s, object a)
    {
        if (!_ui.CheckAccess()) { _ui.BeginInvoke(new Action(()=>OnPlayback(s,a))); return; }
        if (WebPlayer || s != _session) return;
        try
        {
            var i = _session?.GetPlaybackInfo();
            IsPlaying = i?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            Changed?.Invoke();
        }
        catch { }
    }

    void OnTimeline(GlobalSystemMediaTransportControlsSession s, object a)
    {
        if (!_ui.CheckAccess()) { _ui.BeginInvoke(new Action(()=>OnTimeline(s,a))); return; }
        if (WebPlayer || s != _session) return;
        try
        {
            var t = _session?.GetTimelineProperties();
            if (t == null) return;
            Position = t.Position; Duration = t.EndTime - t.StartTime;
            _posStamp = DateTime.UtcNow;
        }
        catch { }
    }

    /// <summary>Текущая позиция с интерполяцией (SMTC обновляет её редко).</summary>
    public TimeSpan LivePosition =>
        IsPlaying ? Position + (DateTime.UtcNow - _posStamp) * _rate : Position;

    static async Task<BitmapImage> LoadThumb(IRandomAccessStreamReference r)
    {
        if (r == null) return null;
        try
        {
            using var s = await r.OpenReadAsync();
            var bytes = new byte[s.Size];
            using var reader = new DataReader(s);
            await reader.LoadAsync((uint)s.Size);
            reader.ReadBytes(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public void PlayPause() => Control("toggle",Native.VK_MEDIA_PLAY);
    public void Next() => Control("next",Native.VK_MEDIA_NEXT);
    public void Prev() => Control("prev",Native.VK_MEDIA_PREV);
    async void Control(string command, byte key)
    {
        if (WebPlayer) { _bridge.Command(command); return; }
        var session = _session;
        if (session == null) return;
        try
        {
            if (command=="toggle") await session.TryTogglePlayPauseAsync();
            else if (command=="next") await session.TrySkipNextAsync();
            else await session.TrySkipPreviousAsync();
        }
        catch { if (Automatic && session==_session) Native.PressKey(key); }
    }
    /// <summary>Перемотка: интерфейс сразу показывает новую позицию, не дожидаясь ответа плеера.</summary>
    public void SeekTo(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (Duration > TimeSpan.Zero && t > Duration) t = Duration;
        Position = t; _posStamp = DateTime.UtcNow;
        Seek(t);
    }
    public async void Seek(TimeSpan t) { if (WebPlayer) _bridge.Command("seek", t.TotalSeconds); else if (_session!=null) try { await _session.TryChangePlaybackPositionAsync(t.Ticks); } catch { } }
}
