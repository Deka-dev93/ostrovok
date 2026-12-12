using NAudio.CoreAudioApi;

namespace Ostrovok.Services;

/// <summary>Читает и меняет громкость и состояние mute устройства вывода Windows по запросу интерфейса.</summary>
public class VolumeService
{
    MMDeviceEnumerator _en;
    MMDevice _dev;

    MMDevice Dev()
    {
        try
        {
            _en ??= new MMDeviceEnumerator();
            var d = _en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (_dev == null || _dev.ID != d.ID) { _dev?.Dispose(); _dev = d; }
            else d.Dispose();
            return _dev;
        }
        catch { return null; }
    }

    long _nextMeterRefresh;
    public double OutputPeak
    {
        get
        {
            try
            {
                if (Environment.TickCount64 >= _nextMeterRefresh)
                {
                    _nextMeterRefresh = Environment.TickCount64 + 1500;
                    Dev();
                }
                return _dev?.AudioMeterInformation.MasterPeakValue ?? 0;
            }
            catch { return 0; }
        }
    }

    public double Level
    {
        get { try { return Dev()?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 0; } catch { return 0; } }
        set { try { var d = Dev(); if (d != null) d.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(value, 0, 1); } catch { } }
    }

    public bool Muted
    {
        get { try { return Dev()?.AudioEndpointVolume.Mute ?? false; } catch { return false; } }
        set { try { var d = Dev(); if (d != null) d.AudioEndpointVolume.Mute = value; } catch { } }
    }

    public string Name
    {
        get
        {
            try
            {
                var n = Dev()?.FriendlyName ?? "Нет устройства";
                int i = n.IndexOf('(');
                return (i > 0 ? n[..i] : n).Trim();
            }
            catch { return "—"; }
        }
    }
}
