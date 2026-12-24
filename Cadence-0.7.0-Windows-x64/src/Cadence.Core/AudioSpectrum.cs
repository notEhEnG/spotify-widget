namespace Cadence.Core;

/// <summary>Zero-dependency radix-2 FFT spectrum analyzer producing smoothed visual bands in [0, 1].</summary>
public sealed class AudioSpectrumAnalyzer
{
    public const int FftSize = 256;
    public const int BandCount = 20;

    private readonly double[] _window = new double[FftSize];
    private readonly double[] _real = new double[FftSize];
    private readonly double[] _imag = new double[FftSize];
    private readonly double[] _bands = new double[BandCount];
    private readonly object _lock = new();
    private double _energy;
    private long _lastSampleTick;

    public AudioSpectrumAnalyzer()
    {
        for (int i = 0; i < FftSize; i++)
            _window[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftSize - 1)));
    }

    public void PushMonoSamples(ReadOnlySpan<float> samples)
    {
        if (samples.Length < FftSize) return;
        int start = samples.Length - FftSize;
        double sumSq = 0;
        for (int i = 0; i < FftSize; i++)
        {
            double s = samples[start + i];
            if (!double.IsFinite(s)) s = 0;
            sumSq += s * s;
            _real[i] = s * _window[i];
            _imag[i] = 0;
        }

        ComputeFft(_real, _imag);

        double rms = Math.Sqrt(sumSq / FftSize);
        double level = Math.Clamp(Math.Log10(1 + rms * 28) / 1.15, 0, 1);

        const int half = FftSize / 2;
        lock (_lock)
        {
            _energy = level > _energy ? _energy * 0.45 + level * 0.55 : _energy * 0.84 + level * 0.16;
            for (int b = 0; b < BandCount; b++)
            {
                int binStart = Math.Clamp((int)Math.Floor(Math.Pow(half, (double)b / BandCount)), 1, half - 1);
                int binEnd = Math.Clamp((int)Math.Ceiling(Math.Pow(half, (double)(b + 1) / BandCount)), binStart + 1, half);
                double peak = 0;
                for (int k = binStart; k < binEnd; k++)
                {
                    double mag = Math.Sqrt(_real[k] * _real[k] + _imag[k] * _imag[k]) / (FftSize * 0.35);
                    if (mag > peak) peak = mag;
                }
                double normalized = Math.Clamp(Math.Log10(1 + peak * 18) / 1.1, 0, 1);
                double prev = _bands[b];
                _bands[b] = normalized > prev ? prev * 0.35 + normalized * 0.65 : prev * 0.82 + normalized * 0.18;
            }
            _lastSampleTick = Environment.TickCount64;
        }
    }

    public bool TryCopyBands(double[] destination, out double energy)
    {
        lock (_lock)
        {
            long ageMs = Environment.TickCount64 - _lastSampleTick;
            if (_lastSampleTick == 0 || ageMs > 450 || _energy < 0.015)
            {
                energy = 0;
                return false;
            }
            int count = Math.Min(destination.Length, BandCount);
            Array.Copy(_bands, destination, count);
            energy = _energy;
            return true;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            Array.Clear(_bands);
            _energy = 0;
            _lastSampleTick = 0;
        }
    }

    private static void ComputeFft(double[] real, double[] imag)
    {
        int n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2.0 * Math.PI / len;
            double wlenRe = Math.Cos(ang);
            double wlenIm = Math.Sin(ang);
            int half = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                double wRe = 1.0, wIm = 0.0;
                for (int j = 0; j < half; j++)
                {
                    int u = i + j, v = u + half;
                    double vRe = real[v] * wRe - imag[v] * wIm;
                    double vIm = real[v] * wIm + imag[v] * wRe;
                    real[v] = real[u] - vRe;
                    imag[v] = imag[u] - vIm;
                    real[u] += vRe;
                    imag[u] += vIm;
                    double nextRe = wRe * wlenRe - wIm * wlenIm;
                    wIm = wRe * wlenIm + wIm * wlenRe;
                    wRe = nextRe;
                }
            }
        }
    }
}
