using NAudio.Wave;

namespace LyricBar;

/// <summary>
/// 系统输出环回采集 + 简易 FFT，只是为了画频谱条。
/// 不录音、不落盘、不联网：采样数据算完就丢，进程退出即结束。
/// </summary>
public sealed class VizEngine : IDisposable
{
    private const int FftSize = 1024;
    private const int MaxBars = 64;

    private readonly object _gate = new();
    private readonly float[] _ring = new float[FftSize];
    private int _ringPos;
    private bool _hasData;

    private readonly float[] _bands = new float[MaxBars];
    private readonly float[] _bandPeak = new float[MaxBars];
    private float _gain = 0.02f;
    private float _framePeak;
    private readonly float[] _smooth = new float[MaxBars];
    private readonly float[] _fftRe = new float[FftSize];
    private readonly float[] _fftIm = new float[FftSize];
    private readonly float[] _window = new float[FftSize];
    private readonly int[] _bitrev = new int[FftSize];
    private readonly float[] _twCos = new float[FftSize / 2];
    private readonly float[] _twSin = new float[FftSize / 2];

    private WasapiLoopbackCapture? _capture;
    private int _sampleRate = 48000;

    private int _barCount = 24;
    private int _lowHz = 80;
    private int _highHz = 12000;
    private double _sensitivity = 1.0;

    public VizEngine()
    {
        for (var i = 0; i < FftSize; i++)
        {
            _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1)));
        }

        var bits = (int)Math.Log2(FftSize);
        for (var i = 0; i < FftSize; i++)
        {
            var r = 0;
            for (var b = 0; b < bits; b++)
            {
                if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
            }

            _bitrev[i] = r;
        }

        for (var i = 0; i < FftSize / 2; i++)
        {
            _twCos[i] = (float)Math.Cos(-2 * Math.PI * i / FftSize);
            _twSin[i] = (float)Math.Sin(-2 * Math.PI * i / FftSize);
        }
    }

    public bool IsRunning => _capture is not null;

    public void Configure(int bars, int lowHz, int highHz, double sensitivity)
    {
        _barCount = Math.Clamp(bars, 2, MaxBars);
        _lowHz = Math.Clamp(lowHz, 20, 2000);
        _highHz = Math.Clamp(highHz, _lowHz + 200, 20000);
        _sensitivity = Math.Clamp(sensitivity, 0.2, 4.0);
    }

    /// <summary>开始抓系统输出。设备不存在/被占用时不抛，返回 false。</summary>
    public bool Start()
    {
        if (_capture is not null) return true;

        try
        {
            _capture = new WasapiLoopbackCapture();
            _sampleRate = _capture.WaveFormat.SampleRate;
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += OnStopped;
            _capture.StartRecording();
            Log.Write($"Viz: start {_sampleRate}Hz {_capture.WaveFormat.Channels}ch");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Viz.Start failed", ex);
            _capture?.Dispose();
            _capture = null;
            return false;
        }
    }

    public void Stop()
    {
        var capture = _capture;
        _capture = null;
        if (capture is null) return;

        try
        {
            capture.StopRecording();
            capture.DataAvailable -= OnData;
            capture.RecordingStopped -= OnStopped;
            capture.Dispose();
        }
        catch (Exception ex)
        {
            Log.Write("Viz.Stop failed", ex);
        }

        lock (_gate)
        {
            Array.Clear(_bands);
            Array.Clear(_smooth);
            _hasData = false;
        }
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null) Log.Write("Viz recording stopped", e.Exception);
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var fmt = _capture?.WaveFormat;
        if (fmt is null || e.BytesRecorded == 0) return;

        var channels = fmt.Channels;
        var samples = e.BytesRecorded / 4 / Math.Max(1, channels);

        lock (_gate)
        {
            for (var i = 0; i < samples; i++)
            {
                var sum = 0f;
                for (var c = 0; c < channels; c++)
                {
                    var offset = (i * channels + c) * 4;
                    if (offset + 4 > e.BytesRecorded) break;
                    sum += BitConverter.ToSingle(e.Buffer, offset);
                }

                _ring[_ringPos] = sum / channels;
                _ringPos = (_ringPos + 1) % FftSize;
                _hasData = true;
            }
        }
    }

    /// <summary>取一次频谱快照（长度 = 根数），内部做快升慢降的平滑。</summary>
    public float[] Snapshot()
    {
        lock (_gate)
        {
            if (!_hasData)
            {
                for (var i = 0; i < _smooth.Length; i++) _smooth[i] *= 0.92f;
                return _smooth;
            }

            // 环形缓冲重排成时序并加窗
            for (var i = 0; i < FftSize; i++)
            {
                _fftRe[i] = _ring[(_ringPos + i) % FftSize] * _window[i];
                _fftIm[i] = 0;
            }
        }

        Fft();

        var nyquist = _sampleRate / 2.0;
        var low = Math.Min(_lowHz, nyquist * 0.9);
        var high = Math.Min(_highHz, nyquist * 0.98);
        if (high <= low) high = Math.Min(nyquist * 0.98, low + 500);

        var ratio = high / low;
        lock (_gate)
        {
            _framePeak = 0f;

            for (var b = 0; b < _barCount; b++)
            {
                var f0 = low * Math.Pow(ratio, b / (double)_barCount);
                var f1 = low * Math.Pow(ratio, (b + 1) / (double)_barCount);
                var bin0 = Math.Max(1, (int)(f0 / nyquist * (FftSize / 2)));
                var bin1 = Math.Min(FftSize / 2 - 1, (int)(f1 / nyquist * (FftSize / 2)));
                if (bin1 <= bin0) bin1 = bin0 + 1;

                var peak = 0f;
                for (var bin = bin0; bin <= bin1; bin++)
                {
                    var re = _fftRe[bin] / (FftSize / 4f);
                    var im = _fftIm[bin] / (FftSize / 4f);
                    var mag = MathF.Sqrt(re * re + im * im);
                    if (mag > peak) peak = mag;
                }

                // 全段共用一个自适应增益：保留各频段的相对高低，但整体响度稳定
                if (peak > _framePeak) _framePeak = peak;
                _bands[b] = peak;
            }

            // 自适应增益：峰值上来得快、落得慢，避免副歌一直顶格、轻声完全没形
            _gain = _framePeak > _gain
                ? _gain + (_framePeak - _gain) * 0.35f
                : _gain * 0.992f + _framePeak * 0.008f;
            if (_gain < 1e-4f) _gain = 1e-4f;

            for (var b = 0; b < MaxBars; b++)
            {
                var mag = b < _barCount ? _bands[b] : 0f;

                // 全局归一 + 本段归一各占一半：低频有量感，高频也不至于贴地不动
                _bandPeak[b] = MathF.Max(mag, _bandPeak[b] * 0.96f);
                var gNorm = _gain > 1e-5f ? mag / _gain : 0f;
                var bNorm = _bandPeak[b] > 1e-5f ? mag / _bandPeak[b] : 0f;
                var mix = 0.58f * gNorm + 0.42f * bNorm;

                var target = MathF.Pow(Math.Clamp(mix * 1.2f * (float)_sensitivity, 0f, 1f), 0.65f);
                var cur = _smooth[b];
                // 快升慢降：冲上去跟手，落下来慢慢收
                _smooth[b] = target > cur ? cur + (target - cur) * 0.65f : cur * 0.86f + target * 0.14f;
                if (_smooth[b] < 0.004f) _smooth[b] = 0f;
            }

            return _smooth;
        }
    }

    /// <summary>原地迭代基-2 FFT（输入已在 _fftRe/_fftIm）。</summary>
    private void Fft()
    {
        for (var i = 0; i < FftSize; i++)
        {
            var j = _bitrev[i];
            if (j <= i) continue;
            ( _fftRe[i], _fftRe[j] ) = (_fftRe[j], _fftRe[i]);
            ( _fftIm[i], _fftIm[j] ) = (_fftIm[j], _fftIm[i]);
        }

        for (var size = 2; size <= FftSize; size <<= 1)
        {
            var half = size >> 1;
            var step = FftSize / size;
            for (var start = 0; start < FftSize; start += size)
            {
                for (var k = 0; k < half; k++)
                {
                    var cos = _twCos[k * step];
                    var sin = _twSin[k * step];
                    var i0 = start + k;
                    var i1 = i0 + half;
                    var tr = _fftRe[i1] * cos - _fftIm[i1] * sin;
                    var ti = _fftRe[i1] * sin + _fftIm[i1] * cos;
                    _fftRe[i1] = _fftRe[i0] - tr;
                    _fftIm[i1] = _fftIm[i0] - ti;
                    _fftRe[i0] += tr;
                    _fftIm[i0] += ti;
                }
            }
        }
    }

    public void Dispose() => Stop();
}
