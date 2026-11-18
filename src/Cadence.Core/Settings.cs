using System.Text.Json;

namespace Cadence.Core;

public sealed record WidgetSettings
{
    public string Mode { get; init; } = "Mini";
    public string BackgroundStyle { get; init; } = "Album";
    public bool ShowRemainingTime { get; init; }
    public bool AnimatedWaveform { get; init; } = true;
    public string WaveIntensity { get; init; } = "Normal";
    public bool CompactPlayer { get; init; }
    public bool StartHidden { get; init; }
    public string[] MarkedTracks { get; init; } = [];
    public bool AlwaysOnTop { get; init; } = true;
    public bool OnlineLyrics { get; init; }
    public bool AllMediaApps { get; init; }
    public bool ReducedMotion { get; init; }
    public double? Left { get; init; }
    public double? Top { get; init; }
    public double Width { get; init; } = 560;
    public const double DefaultMiniWidth = 360;
    public const double MinimumMiniWidth = 300;
    public const double MaximumWidth = 900;
    public double MiniWidth { get; init; } = DefaultMiniWidth;
    public double LyricOffsetSeconds { get; init; }
    public WidgetSettings Sanitize() => this with
    {
        Mode = Mode is "Lyrics" or "Artwork" or "Mini" ? Mode : "Mini",
        BackgroundStyle = BackgroundStyle is "Glass" or "Album" ? BackgroundStyle : "Album",
        WaveIntensity = WaveIntensity is "Off" or "Subtle" or "Normal" ? WaveIntensity : "Normal",
        MarkedTracks = MarkedTracks ?? [],
        Width = double.IsFinite(Width) ? Math.Clamp(Width, 340, MaximumWidth) : 560,
        MiniWidth = double.IsFinite(MiniWidth) ? Math.Clamp(MiniWidth, MinimumMiniWidth, MaximumWidth) : DefaultMiniWidth,
        Left = Left is { } x && double.IsFinite(x) ? x : null,
        Top = Top is { } y && double.IsFinite(y) ? y : null,
        LyricOffsetSeconds = double.IsFinite(LyricOffsetSeconds) ? Math.Clamp(LyricOffsetSeconds, -10, 10) : 0
    };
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
