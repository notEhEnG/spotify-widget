namespace Cadence.Core;

public readonly record struct RhythmFrame(double Bass, double Treble, double Energy, double Hit);

public sealed class ImmersiveRhythm
{
    private double _position = double.NaN, _lastHit = double.NegativeInfinity;
    private double _previousBass, _averageBass, _hit;

    public void Reset()
    {
        _position = double.NaN;
        _lastHit = double.NegativeInfinity;
        _previousBass = _averageBass = _hit = 0;
    }

    public RhythmFrame Sample(double position, ReadOnlySpan<double> bands, double energy, bool demo)
    {
        if (!double.IsFinite(position) || position < 0) { Reset(); return default; }
        if (demo)
        {
            // Clock-driven preview with a drifting tempo, downbeat accents and offbeat hats.
            double beat = position * 1.9 + 0.4 * Math.Sin(position * 0.8);
            double hit = Math.Exp(-4 * (beat % 1)) * (beat % 4 < 1 ? 1 : 0.75);
            double hat = Math.Exp(-6 * ((beat + 0.5) % 1));
            return new(0.16 + 0.8 * hit, 0.12 + 0.8 * hat, 0.26 + 0.5 * hit + 0.2 * hat, hit);
        }

        if (bands.IsEmpty || !double.IsFinite(energy) || energy < 0.015)
        {
            Reset();
            _position = position;
            return default;
        }

        // The analyzer already smooths its logarithmic bands. Detect rises above a
        // slower bass average so a sustained note cannot keep firing pulses.
        double bass = Peak(bands[..Math.Max(1, bands.Length / 5)]);
        double treble = Peak(bands[(bands.Length * 3 / 5)..]);
        double dt = position - _position;
        if (!double.IsFinite(dt) || dt < -0.1 || dt > 0.6)
        {
            Reset();
            _averageBass = _previousBass = bass;
            dt = 0;
        }
        _position = position;
        dt = Math.Max(0, dt);
        double attack = bass - _averageBass - (0.03 + 0.08 * _averageBass);
        _hit *= Math.Exp(-dt * 7);
        if (attack > 0 && bass - _previousBass > 0.025 && position - _lastHit >= 0.14)
        {
            _hit = Math.Max(_hit, Math.Min(1, attack * 4));
            _lastHit = position;
        }
        _averageBass += (bass - _averageBass) * (1 - Math.Exp(-dt / 0.28));
        _previousBass = bass;
        return new(bass, Math.Min(1, treble * 1.8), Math.Min(1, energy), _hit);
    }

    private static double Peak(ReadOnlySpan<double> bands)
    {
        double peak = 0;
        foreach (double band in bands)
            if (double.IsFinite(band)) peak = Math.Max(peak, band);
        return Math.Min(1, peak);
    }
}
