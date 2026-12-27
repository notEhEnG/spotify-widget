using System.Text.Json;

namespace Cadence.Core;

public sealed record WidgetSettings
{
    public string Mode { get; init; } = "Mini";
    public string BackgroundStyle { get; init; } = "Album";
    public string Visualizer { get; init; } = "Afterglow";
    public string ImmersiveLayout { get; init; } = "Flow";
    public string LyricInk { get; init; } = "Prism";
    public bool EnglishSubtitles { get; init; } = true;
    public bool ShowRemainingTime { get; init; }
    public bool AnimatedWaveform { get; init; } = true;
    public bool AudioReactiveWave { get; init; } = true;
    public string WaveIntensity { get; init; } = "Normal";
    public string WaveColors { get; init; } = "Album";
    public bool CompactPlayer { get; init; }
    public bool StartHidden { get; init; }
    public string[] MarkedTracks { get; init; } = [];
    public bool AlwaysOnTop { get; init; } = true;
    public bool GhostMode { get; init; }
    public double GhostOpacity { get; init; } = 0.78;
    public double CardOpacity { get; init; } = 0.86;
    public string LyricScale { get; init; } = "Medium";
    public double BackgroundDim { get; init; }
    public bool PinHud { get; init; }
    public string ImmersiveMonitor { get; init; } = "";
    public bool SyncSpotifyLikes { get; init; }
    public bool TrackPeekWhenTucked { get; init; } = true;
    public bool RememberDock { get; init; }
    public string LastDock { get; init; } = "Floating";
    public bool OnlineLyrics { get; init; }
    public bool PersistLyricCache { get; init; } = true;
    public bool AllMediaApps { get; init; }
    public bool ReducedMotion { get; init; }
    public double? Left { get; init; }
    public double? Top { get; init; }
    public double Width { get; init; } = 560;
    public const double DefaultMiniWidth = 360;
    public const double MinimumMiniWidth = 300;
    public const double DefaultStripWidth = 460;
    public const double MinimumStripWidth = 320;
    public const double MaximumWidth = 900;
    public double MiniWidth { get; init; } = DefaultMiniWidth;
    public double StripWidth { get; init; } = DefaultStripWidth;
    public double LyricOffsetSeconds { get; init; }
    public Dictionary<string, double> TrackOffsets { get; init; } = new();

    public WidgetSettings Sanitize()
    {
        var cleanOffsets = new Dictionary<string, double>();
        if (TrackOffsets is not null)
        {
            foreach (var pair in TrackOffsets.TakeLast(200))
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && double.IsFinite(pair.Value))
                {
                    cleanOffsets[pair.Key] = Math.Clamp(Math.Round(pair.Value, 2), -10, 10);
                }
            }
        }

        return this with
        {
            Mode = Mode is "Lyrics" or "Artwork" or "Mini" or "Strip" ? Mode : "Mini",
            BackgroundStyle = BackgroundStyle is "Glass" or "Album" ? BackgroundStyle : "Album",
            Visualizer = Visualizer is "Opal" or "Tide" or "Midnight" or "Afterglow" or "Vinyl" or "Eclipse" ? Visualizer : "Afterglow",
            LyricInk = LyricInk is "Album" or "Sweep" or "White" ? LyricInk : "Prism",
            ImmersiveLayout = ImmersiveLayout is "Focus" or "Scene" ? ImmersiveLayout : "Flow",
            WaveIntensity = WaveIntensity is "Off" or "Subtle" or "Normal" ? WaveIntensity : "Normal",
            WaveColors = WaveColors is "Album" or "Sunset" or "Aurora" or "Prism" ? WaveColors : "Album",
            LastDock = LastDock is "Floating" or "TopPlayer" or "RightTab" ? LastDock : "Floating",
            MarkedTracks = MarkedTracks?.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToArray() ?? [],
            GhostOpacity = double.IsFinite(GhostOpacity) ? Math.Clamp(GhostOpacity, 0.35, 0.90) : 0.78,
            CardOpacity = double.IsFinite(CardOpacity) ? Math.Clamp(CardOpacity, 0.5, 1) : 0.86,
            LyricScale = LyricScale is "Small" or "Large" or "ExtraLarge" ? LyricScale : "Medium",
            BackgroundDim = double.IsFinite(BackgroundDim) ? Math.Clamp(BackgroundDim, 0, 0.65) : 0,
            ImmersiveMonitor = ImmersiveMonitor is { Length: > 0 and <= 128 } monitor &&
                !monitor.Any(char.IsControl) ? monitor.Trim() : "",
            Width = double.IsFinite(Width) ? Math.Clamp(Width, 340, MaximumWidth) : 560,
            MiniWidth = double.IsFinite(MiniWidth) ? Math.Clamp(MiniWidth, MinimumMiniWidth, MaximumWidth) : DefaultMiniWidth,
            StripWidth = double.IsFinite(StripWidth) ? Math.Clamp(StripWidth, MinimumStripWidth, MaximumWidth) : DefaultStripWidth,
            Left = Left is { } x && double.IsFinite(x) ? x : null,
            Top = Top is { } y && double.IsFinite(y) ? y : null,
            LyricOffsetSeconds = double.IsFinite(LyricOffsetSeconds) ? Math.Clamp(LyricOffsetSeconds, -10, 10) : 0,
            TrackOffsets = cleanOffsets
        };
    }

    public double EffectiveLyricOffset(string? trackKey) =>
        !string.IsNullOrWhiteSpace(trackKey) && TrackOffsets.TryGetValue(trackKey, out var saved)
            ? Math.Clamp(saved, -10, 10)
            : LyricOffsetSeconds;
}

/// <summary>Append-only settings journal keeps earlier preferences recoverable.</summary>
public sealed class SettingsJournal(string path)
{
    private readonly SemaphoreSlim _gate = new(1);
    public WidgetSettings Load()
    {
        try
        {
            if (!File.Exists(path)) return new();
            foreach (var row in File.ReadLines(path).Reverse())
            {
                try { if (JsonSerializer.Deserialize<WidgetSettings>(row) is { } settings) return settings.Sanitize(); }
                catch (JsonException) { /* A partial final write must not lose previous settings. */ }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new();
    }
    public async Task SaveAsync(WidgetSettings settings)
    {
        await _gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string separator = "";
            if (File.Exists(path))
            {
                using var existing = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (existing.Length > 0)
                {
                    existing.Seek(-1, SeekOrigin.End);
                    if (existing.ReadByte() is not (10 or 13)) separator = Environment.NewLine;
                }
            }
            await File.AppendAllTextAsync(path, separator + JsonSerializer.Serialize(settings.Sanitize()) + Environment.NewLine);
        }
        finally { _gate.Release(); }
    }
}
