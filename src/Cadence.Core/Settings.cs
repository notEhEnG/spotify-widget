using System.Text.Json;

namespace Cadence.Core;

public sealed record WidgetSettings
{
    public string Mode { get; init; } = "Lyrics";
    public bool AlwaysOnTop { get; init; } = true;
    public bool OnlineLyrics { get; init; }
    public bool AllMediaApps { get; init; }
    public bool ReducedMotion { get; init; }
    public double? Left { get; init; }
    public double? Top { get; init; }
    public double Width { get; init; } = 400;
    public double LyricOffsetSeconds { get; init; }
    public WidgetSettings Sanitize() => this with
    {
        Mode = Mode is "Lyrics" or "Artwork" or "Mini" ? Mode : "Lyrics",
        Width = double.IsFinite(Width) ? Math.Clamp(Width, 340, 620) : 400,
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
            await File.AppendAllTextAsync(path, JsonSerializer.Serialize(settings.Sanitize()) + Environment.NewLine);
        }
        finally { _gate.Release(); }
    }
}
