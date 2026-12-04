using System.Runtime.InteropServices;

namespace Flick.App.Services;

/// <summary>
/// Synthesizes Secure's playful cat sounds (meow, chime, tap, hiss, and looping purr)
/// in-memory as 16-bit PCM and plays them via WinMM waveOut with zero external audio assets.
/// </summary>
public sealed class CatLockAudioService : IDisposable
{
    private const int SampleRate = 44100;
    private const ushort WaveFormatPcm = 1;
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint WhdrBeginLoop = 0x00000004;
    private const uint WhdrEndLoop = 0x00000008;
    private const uint WhdrDone = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public nint lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public nint dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public nint lpNext;
        public nint reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out nint phwo, uint uDeviceID, ref WAVEFORMATEX pwfx, nint dwCallback, nint dwInstance, uint fdwOpen);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(nint hwo);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(nint hwo);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(nint hwo, nint pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(nint hwo, nint pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(nint hwo, nint pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveOutSetVolume(nint hwo, uint dwVolume);

    private readonly object _purrGate = new();
    private nint _purrWaveOut;
    private nint _purrHdrPtr;
    private nint _purrDataPtr;
    private bool _disposed;

    public void PlayMeow(int volumePercent)
    {
        if (_disposed || volumePercent <= 0) return;
        float vol = Math.Clamp(volumePercent, 0, 100) / 100f;
        short[] samples = GenerateMeow(vol);
        PlayOneShotAsync(samples);
    }

    public void PlayChime(int volumePercent)
    {
        if (_disposed || volumePercent <= 0) return;
        float vol = Math.Clamp(volumePercent, 0, 100) / 100f;
        short[] samples = GenerateChime(vol);
        PlayOneShotAsync(samples);
    }

    public void PlayTap(int volumePercent)
    {
        if (_disposed || volumePercent <= 0) return;
        float vol = Math.Clamp(volumePercent, 0, 100) / 100f;
        short[] samples = GenerateTap(vol);
        PlayOneShotAsync(samples);
    }

    public void PlayHiss(int volumePercent)
    {
        if (_disposed || volumePercent <= 0) return;
        float vol = Math.Clamp(volumePercent, 0, 100) / 100f;
        short[] samples = GenerateHiss(vol);
        PlayOneShotAsync(samples);
    }

    public void StartPurr(int volumePercent)
    {
        if (_disposed) return;
        StopPurr();
        if (volumePercent <= 0) return;

        lock (_purrGate)
        {
            if (_disposed) return;

            var wfx = CreateMonoFormat();
            if (waveOutOpen(out _purrWaveOut, WaveMapper, ref wfx, 0, 0, 0) != 0 || _purrWaveOut == 0)
            {
                _purrWaveOut = 0;
                return;
            }

            short[] samples = GeneratePurrLoop(1.0f);
            int byteLen = samples.Length * sizeof(short);
            _purrDataPtr = Marshal.AllocHGlobal(byteLen);
            Marshal.Copy(samples, 0, _purrDataPtr, samples.Length);

            var hdr = new WAVEHDR
            {
                lpData = _purrDataPtr,
                dwBufferLength = (uint)byteLen,
                dwFlags = WhdrBeginLoop | WhdrEndLoop,
                dwLoops = 0xFFFFFFFF
            };
            _purrHdrPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
            Marshal.StructureToPtr(hdr, _purrHdrPtr, false);

            uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
            if (waveOutPrepareHeader(_purrWaveOut, _purrHdrPtr, hdrSize) == 0)
            {
                ApplyWaveOutVolume(_purrWaveOut, volumePercent);
                waveOutWrite(_purrWaveOut, _purrHdrPtr, hdrSize);
            }
        }
    }

    public void UpdatePurrVolume(int volumePercent)
    {
        lock (_purrGate)
        {
            if (_purrWaveOut != 0)
            {
                ApplyWaveOutVolume(_purrWaveOut, volumePercent);
            }
        }
    }

    public void StopPurr()
    {
        lock (_purrGate)
        {
            if (_purrWaveOut != 0)
            {
                try
                {
                    waveOutReset(_purrWaveOut);
                    if (_purrHdrPtr != 0)
                    {
                        waveOutUnprepareHeader(_purrWaveOut, _purrHdrPtr, (uint)Marshal.SizeOf<WAVEHDR>());
                    }
                    waveOutClose(_purrWaveOut);
                }
                catch { }
                _purrWaveOut = 0;
            }

            if (_purrHdrPtr != 0)
            {
                Marshal.FreeHGlobal(_purrHdrPtr);
                _purrHdrPtr = 0;
            }

            if (_purrDataPtr != 0)
            {
                Marshal.FreeHGlobal(_purrDataPtr);
                _purrDataPtr = 0;
            }
        }
    }

    private static void ApplyWaveOutVolume(nint hwo, int volumePercent)
    {
        ushort level = (ushort)(Math.Clamp(volumePercent, 0, 100) / 100.0 * 0xFFFF);
        uint stereo = (uint)(level | (level << 16));
        waveOutSetVolume(hwo, stereo);
    }

    private void PlayOneShotAsync(short[] samples)
    {
        _ = Task.Run(() =>
        {
            if (_disposed) return;

            var wfx = CreateMonoFormat();
            if (waveOutOpen(out nint hwo, WaveMapper, ref wfx, 0, 0, 0) != 0 || hwo == 0)
            {
                return;
            }

            int byteLen = samples.Length * sizeof(short);
            nint dataPtr = Marshal.AllocHGlobal(byteLen);
            nint hdrPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
            try
            {
                Marshal.Copy(samples, 0, dataPtr, samples.Length);
                var hdr = new WAVEHDR
                {
                    lpData = dataPtr,
                    dwBufferLength = (uint)byteLen
                };
                Marshal.StructureToPtr(hdr, hdrPtr, false);

                uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                if (waveOutPrepareHeader(hwo, hdrPtr, hdrSize) == 0)
                {
                    waveOutWrite(hwo, hdrPtr, hdrSize);
                    int durationMs = (int)Math.Ceiling(samples.Length * 1000.0 / SampleRate) + 40;
                    int waited = 0;
                    while (waited < durationMs && !_disposed)
                    {
                        Thread.Sleep(20);
                        waited += 20;
                        var current = Marshal.PtrToStructure<WAVEHDR>(hdrPtr);
                        if ((current.dwFlags & WhdrDone) != 0)
                        {
                            break;
                        }
                    }
                    waveOutReset(hwo);
                    waveOutUnprepareHeader(hwo, hdrPtr, hdrSize);
                }
            }
            catch { }
            finally
            {
                waveOutClose(hwo);
                Marshal.FreeHGlobal(hdrPtr);
                Marshal.FreeHGlobal(dataPtr);
            }
        });
    }

    private static WAVEFORMATEX CreateMonoFormat() => new()
    {
        wFormatTag = WaveFormatPcm,
        nChannels = 1,
        nSamplesPerSec = SampleRate,
        wBitsPerSample = 16,
        nBlockAlign = 2,
        nAvgBytesPerSec = SampleRate * 2,
        cbSize = 0
    };

    private static short[] GenerateMeow(float volume)
    {
        const double duration = 0.35;
        int count = (int)(SampleRate * duration);
        var samples = new short[count];
        double phase = 0;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double baseFreq = t < 0.12
                ? 380.0 * Math.Pow(780.0 / 380.0, t / 0.12)
                : 780.0 * Math.Pow(500.0 / 780.0, (t - 0.12) / (duration - 0.12));

            double lfo = 12.0 * Math.Sin(2.0 * Math.PI * 25.0 * t);
            double freq = baseFreq + lfo;
            phase += freq / SampleRate;

            // Triangle wave
            double frac = phase - Math.Floor(phase);
            double tri = 4.0 * Math.Abs(frac - 0.5) - 1.0;

            double env = t < 0.06
                ? 0.01 + (0.20 - 0.01) * (t / 0.06)
                : 0.20 * Math.Pow(0.01 / 0.20, (t - 0.06) / (duration - 0.06));

            samples[i] = ToSample(tri * env * volume * 1.4);
        }
        return samples;
    }

    private static short[] GenerateChime(float volume)
    {
        double[] notes = [523.25, 659.25, 783.99, 1046.50];
        const double stagger = 0.07;
        const double noteLen = 0.25;
        double total = (notes.Length - 1) * stagger + noteLen;
        int count = (int)(SampleRate * total);
        var mix = new double[count];

        for (int n = 0; n < notes.Length; n++)
        {
            int startSample = (int)(n * stagger * SampleRate);
            int lenSamples = (int)(noteLen * SampleRate);
            double freq = notes[n];

            for (int i = 0; i < lenSamples && startSample + i < count; i++)
            {
                double t = (double)i / SampleRate;
                double env = t < 0.02
                    ? 0.01 + (0.12 - 0.01) * (t / 0.02)
                    : 0.12 * Math.Pow(0.01 / 0.12, (t - 0.02) / (noteLen - 0.02));
                mix[startSample + i] += Math.Sin(2.0 * Math.PI * freq * t) * env;
            }
        }

        var samples = new short[count];
        for (int i = 0; i < count; i++)
        {
            samples[i] = ToSample(mix[i] * volume * 1.4);
        }
        return samples;
    }

    private static short[] GenerateTap(float volume)
    {
        const double duration = 0.06;
        int count = (int)(SampleRate * duration);
        var samples = new short[count];
        double phase = 0;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double freq = 140.0 * Math.Pow(70.0 / 140.0, t / duration);
            phase += freq / SampleRate;
            double env = 0.14 * Math.Pow(0.01 / 0.14, t / duration);
            samples[i] = ToSample(Math.Sin(2.0 * Math.PI * phase) * env * volume * 1.5);
        }
        return samples;
    }

    private static short[] GenerateHiss(float volume)
    {
        const double duration = 0.22;
        int count = (int)(SampleRate * duration);
        var samples = new short[count];
        var rng = new Random(42);

        // Simple 2-pole bandpass around 3400 Hz, Q = 1.6
        double w0 = 2.0 * Math.PI * 3400.0 / SampleRate;
        double alpha = Math.Sin(w0) / (2.0 * 1.6);
        double b0 = alpha;
        double b2 = -alpha;
        double a0 = 1.0 + alpha;
        double a1 = -2.0 * Math.Cos(w0);
        double a2 = 1.0 - alpha;

        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double x0 = rng.NextDouble() * 2.0 - 1.0;
            double y0 = (b0 * x0 + b2 * x2 - a1 * y1 - a2 * y2) / a0;
            x2 = x1;
            x1 = x0;
            y2 = y1;
            y1 = y0;

            double env = t < 0.02
                ? 0.01 + (0.09 - 0.01) * (t / 0.02)
                : 0.09 * Math.Pow(0.001 / 0.09, (t - 0.02) / (duration - 0.02));

            samples[i] = ToSample(y0 * env * volume * 2.0);
        }
        return samples;
    }

    private static short[] GeneratePurrLoop(float volume)
    {
        // 5 seconds = 18 full cycles of 3.6 Hz LFO for seamless looping
        const double duration = 5.0;
        int count = (int)(SampleRate * duration);
        var samples = new short[count];

        // 1-pole lowpass around 75 Hz
        double rc = 1.0 / (2.0 * Math.PI * 75.0);
        double dt = 1.0 / SampleRate;
        double alpha = dt / (rc + dt);
        double lp = 0;
        double phase = 0;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            phase = (phase + 42.0 / SampleRate) % 1.0;
            double saw = 2.0 * phase - 1.0;
            lp += alpha * (saw - lp);

            double lfo = 0.12 + 0.08 * Math.Sin(2.0 * Math.PI * 3.6 * t);
            samples[i] = ToSample(lp * lfo * volume * 2.5);
        }
        return samples;
    }

    private static short ToSample(double value)
    {
        double clamped = Math.Clamp(value, -0.98, 0.98);
        return (short)(clamped * short.MaxValue);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopPurr();
    }
}
