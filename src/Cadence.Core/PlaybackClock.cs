namespace Cadence.Core;

/// <summary>Interpolates a media-session timestamp without repeatedly querying Windows.</summary>
public sealed class PlaybackClock
{
    private double _position, _duration, _anchor, _rate;
    private bool _playing;
    public void Update(double position, double duration, bool playing, double now, double rate = 1)
    {
        _duration = double.IsFinite(duration) ? Math.Max(0, duration) : 0;
        _position = double.IsFinite(position) ? Math.Clamp(position, 0, _duration) : 0;
        _anchor = now;
        _rate = double.IsFinite(rate) ? Math.Clamp(rate, 0, 4) : 1;
        _playing = playing;
    }
    public double Position(double now) => Math.Clamp(_position + (_playing ? Math.Max(0, now - _anchor) * _rate : 0), 0, _duration);
    public double Duration => _duration;
    public static string Format(double seconds)
    {
        var value = double.IsFinite(seconds) ? Math.Max(0, (long)seconds) : 0;
        return value >= 3600 ? $"{value / 3600}:{value / 60 % 60:00}:{value % 60:00}" : $"{value / 60}:{value % 60:00}";
    }
}
