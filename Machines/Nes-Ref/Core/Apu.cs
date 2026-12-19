namespace NesRef.Core;

// 2A03 APU: two pulse channels, triangle, noise, DMC, frame counter and the non-linear mixer.
// Clocked once per CPU cycle; produces 16-bit mono samples at SampleRate.
public sealed class Apu
{
    public const int SampleRate = 44100;
    public const double CpuClock = 1789773.0;

    internal static readonly byte[] LengthTable =
    [
        10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14,
        12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30,
    ];

    static readonly float[] PulseMix = BuildPulseMix();
    static readonly float[] TndMix = BuildTndMix();

    readonly Pulse _pulse1 = new(isFirst: true);
    readonly Pulse _pulse2 = new(isFirst: false);
    readonly Triangle _triangle = new();
    readonly Noise _noise = new();
    readonly Dmc _dmc = new();

    int _frameCycle;
    bool _fiveStep;
    bool _irqInhibit;
    bool _frameIrq;
    int _frameResetDelay;
    bool _apuCycle;

    // Resampling and output filters
    double _sampleClock;
    double _sum;
    int _sumCount;
    float _hp90Prev, _hp90Out, _hp440Prev, _hp440Out, _lpOut;
    readonly short[] _samples = new short[8192];
    int _sampleCount;

    public bool IrqLine => _frameIrq || _dmc.Irq;

    public bool DmcDmaPending => _dmc.DmaPending;
    public ushort DmcAddress => _dmc.CurrentAddress;
    public void DmcFill(byte v) => _dmc.Fill(v);

    public void Reset(bool powerOn)
    {
        WriteRegister(0x4015, 0);
        _frameIrq = false;
        _dmc.Irq = false;
        if (powerOn)
        {
            WriteRegister(0x4017, 0);
            for (ushort a = 0x4000; a <= 0x4013; a++)
                WriteRegister(a, 0);
        }
        _frameCycle = 0;
    }

    // ---------------------------------------------------------------- registers

    public void WriteRegister(ushort addr, byte v)
    {
        switch (addr)
        {
            case >= 0x4000 and <= 0x4003: _pulse1.Write(addr & 3, v); break;
            case >= 0x4004 and <= 0x4007: _pulse2.Write(addr & 3, v); break;
            case >= 0x4008 and <= 0x400B: _triangle.Write(addr & 3, v); break;
            case >= 0x400C and <= 0x400F: _noise.Write(addr & 3, v); break;
            case >= 0x4010 and <= 0x4013: _dmc.Write(addr & 3, v); break;

            case 0x4015:
                _pulse1.SetEnabled((v & 0x01) != 0);
                _pulse2.SetEnabled((v & 0x02) != 0);
                _triangle.SetEnabled((v & 0x04) != 0);
                _noise.SetEnabled((v & 0x08) != 0);
                _dmc.SetEnabled((v & 0x10) != 0);
                break;

            case 0x4017:
                _fiveStep = (v & 0x80) != 0;
                _irqInhibit = (v & 0x40) != 0;
                if (_irqInhibit)
                    _frameIrq = false;
                _frameResetDelay = _apuCycle ? 4 : 3;
                break;
        }
    }

    public byte ReadStatus()
    {
        int r = 0;
        if (_pulse1.Length > 0) r |= 0x01;
        if (_pulse2.Length > 0) r |= 0x02;
        if (_triangle.Length > 0) r |= 0x04;
        if (_noise.Length > 0) r |= 0x08;
        if (_dmc.BytesRemaining > 0) r |= 0x10;
        if (_frameIrq) r |= 0x40;
        if (_dmc.Irq) r |= 0x80;
        _frameIrq = false;
        return (byte)r;
    }

    // ---------------------------------------------------------------- clocking

    public void Clock()
    {
        _triangle.ClockTimer();
        _noise.ClockTimer();
        _dmc.ClockTimer();
        if (_apuCycle)
        {
            _pulse1.ClockTimer();
            _pulse2.ClockTimer();
        }
        _apuCycle = !_apuCycle;

        ClockFrameCounter();
        Mix();
    }

    void ClockFrameCounter()
    {
        if (_frameResetDelay > 0 && --_frameResetDelay == 0)
        {
            _frameCycle = 0;
            if (_fiveStep)
            {
                QuarterFrame();
                HalfFrame();
            }
            return;
        }

        _frameCycle++;
        if (!_fiveStep)
        {
            switch (_frameCycle)
            {
                case 7457: QuarterFrame(); break;
                case 14913: QuarterFrame(); HalfFrame(); break;
                case 22371: QuarterFrame(); break;
                case 29828: SetFrameIrq(); break;
                case 29829: QuarterFrame(); HalfFrame(); SetFrameIrq(); break;
                case 29830: SetFrameIrq(); _frameCycle = 0; break;
            }
        }
        else
        {
            switch (_frameCycle)
            {
                case 7457: QuarterFrame(); break;
                case 14913: QuarterFrame(); HalfFrame(); break;
                case 22371: QuarterFrame(); break;
                case 37281: QuarterFrame(); HalfFrame(); break;
                case 37282: _frameCycle = 0; break;
            }
        }
    }

    void SetFrameIrq()
    {
        if (!_irqInhibit)
            _frameIrq = true;
    }

    void QuarterFrame()
    {
        _pulse1.ClockEnvelope();
        _pulse2.ClockEnvelope();
        _triangle.ClockLinear();
        _noise.ClockEnvelope();
    }

    void HalfFrame()
    {
        _pulse1.ClockLengthAndSweep();
        _pulse2.ClockLengthAndSweep();
        _triangle.ClockLength();
        _noise.ClockLength();
    }

    // ---------------------------------------------------------------- output

    void Mix()
    {
        float pulse = PulseMix[_pulse1.Output() + _pulse2.Output()];
        float tnd = TndMix[3 * _triangle.Output() + 2 * _noise.Output() + _dmc.Output];
        _sum += pulse + tnd;
        _sumCount++;

        _sampleClock += SampleRate;
        if (_sampleClock < CpuClock)
            return;
        _sampleClock -= CpuClock;

        float x = (float)(_sum / _sumCount);
        _sum = 0;
        _sumCount = 0;

        // The NES output chain: two first-order high-passes (90 Hz, 440 Hz) and a 14 kHz low-pass.
        const float hp90 = 0.98734f;   // RC / (RC + dt)
        const float hp440 = 0.94110f;
        const float lp14k = 0.66605f;  // dt / (RC + dt)

        _hp90Out = hp90 * (_hp90Out + x - _hp90Prev);
        _hp90Prev = x;
        _hp440Out = hp440 * (_hp440Out + _hp90Out - _hp440Prev);
        _hp440Prev = _hp90Out;
        _lpOut += lp14k * (_hp440Out - _lpOut);

        if (_sampleCount < _samples.Length)
        {
            int s = (int)(_lpOut * 30000f);
            _samples[_sampleCount++] = (short)Math.Clamp(s, short.MinValue, short.MaxValue);
        }
    }

    // Copies the samples produced since the last call and clears the buffer.
    public int DrainSamples(Span<short> destination)
    {
        int n = Math.Min(_sampleCount, destination.Length);
        _samples.AsSpan(0, n).CopyTo(destination);
        _sampleCount = 0;
        return n;
    }

    public int PendingSamples => _sampleCount;

    static float[] BuildPulseMix()
    {
        var t = new float[31];
        for (int i = 1; i < t.Length; i++)
            t[i] = (float)(95.52 / (8128.0 / i + 100.0));
        return t;
    }

    static float[] BuildTndMix()
    {
        var t = new float[203];
        for (int i = 1; i < t.Length; i++)
            t[i] = (float)(163.67 / (24329.0 / i + 100.0));
        return t;
    }

    // ================================================================ channels

    sealed class Envelope
    {
        public bool Start, Loop, Constant;
        public int Volume, Decay, Divider;

        public void Clock()
        {
            if (Start)
            {
                Start = false;
                Decay = 15;
                Divider = Volume;
            }
            else if (Divider == 0)
            {
                Divider = Volume;
                if (Decay > 0)
                    Decay--;
                else if (Loop)
                    Decay = 15;
            }
            else
            {
                Divider--;
            }
        }

        public int Output => Constant ? Volume : Decay;
    }

    sealed class Pulse(bool isFirst)
    {
        static readonly byte[][] Duty =
        [
            [0, 1, 0, 0, 0, 0, 0, 0],
            [0, 1, 1, 0, 0, 0, 0, 0],
            [0, 1, 1, 1, 1, 0, 0, 0],
            [1, 0, 0, 1, 1, 1, 1, 1],
        ];

        readonly Envelope _env = new();
        bool _enabled;
        int _duty, _step, _timer, _period;
        public int Length;

        bool _sweepEnabled, _sweepNegate, _sweepReload;
        int _sweepPeriod, _sweepShift, _sweepDivider;

        public void SetEnabled(bool on)
        {
            _enabled = on;
            if (!on)
                Length = 0;
        }

        public void Write(int reg, byte v)
        {
            switch (reg)
            {
                case 0:
                    _duty = v >> 6;
                    _env.Loop = (v & 0x20) != 0;
                    _env.Constant = (v & 0x10) != 0;
                    _env.Volume = v & 0x0F;
                    break;
                case 1:
                    _sweepEnabled = (v & 0x80) != 0;
                    _sweepPeriod = (v >> 4) & 7;
                    _sweepNegate = (v & 0x08) != 0;
                    _sweepShift = v & 7;
                    _sweepReload = true;
                    break;
                case 2:
                    _period = (_period & 0x700) | v;
                    break;
                case 3:
                    _period = (_period & 0xFF) | ((v & 7) << 8);
                    if (_enabled)
                        Length = LengthTable[v >> 3];
                    _step = 0;
                    _env.Start = true;
                    break;
            }
        }

        public void ClockTimer()
        {
            if (_timer == 0)
            {
                _timer = _period;
                _step = (_step + 1) & 7;
            }
            else
            {
                _timer--;
            }
        }

        public void ClockEnvelope() => _env.Clock();

        int SweepTarget()
        {
            int change = _period >> _sweepShift;
            if (_sweepNegate)
                return _period - change - (isFirst ? 1 : 0);
            return _period + change;
        }

        bool Muted => _period < 8 || SweepTarget() > 0x7FF;

        public void ClockLengthAndSweep()
        {
            if (!_env.Loop && Length > 0)
                Length--;

            if (_sweepDivider == 0 && _sweepEnabled && _sweepShift > 0 && !Muted)
            {
                int target = SweepTarget();
                _period = Math.Max(0, target);
            }

            if (_sweepDivider == 0 || _sweepReload)
            {
                _sweepDivider = _sweepPeriod;
                _sweepReload = false;
            }
            else
            {
                _sweepDivider--;
            }
        }

        public int Output()
        {
            if (Length == 0 || Muted || Duty[_duty][_step] == 0)
                return 0;
            return _env.Output;
        }
    }

    sealed class Triangle
    {
        static readonly byte[] Sequence =
        [
            15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0,
            0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
        ];

        bool _enabled, _control, _reloadFlag;
        int _period, _timer, _step, _linear, _linearReload;
        public int Length;

        public void SetEnabled(bool on)
        {
            _enabled = on;
            if (!on)
                Length = 0;
        }

        public void Write(int reg, byte v)
        {
            switch (reg)
            {
                case 0:
                    _control = (v & 0x80) != 0;
                    _linearReload = v & 0x7F;
                    break;
                case 2:
                    _period = (_period & 0x700) | v;
                    break;
                case 3:
                    _period = (_period & 0xFF) | ((v & 7) << 8);
                    if (_enabled)
                        Length = LengthTable[v >> 3];
                    _reloadFlag = true;
                    break;
            }
        }

        public void ClockTimer()
        {
            if (_timer == 0)
            {
                _timer = _period;
                if (Length > 0 && _linear > 0)
                    _step = (_step + 1) & 31;
            }
            else
            {
                _timer--;
            }
        }

        public void ClockLinear()
        {
            if (_reloadFlag)
                _linear = _linearReload;
            else if (_linear > 0)
                _linear--;
            if (!_control)
                _reloadFlag = false;
        }

        public void ClockLength()
        {
            if (!_control && Length > 0)
                Length--;
        }

        // Ultrasonic periods are silenced at mid-level instead of producing aliasing.
        public int Output() => _period < 2 ? 7 : Sequence[_step];
    }

    sealed class Noise
    {
        static readonly ushort[] Periods = [4, 8, 16, 32, 64, 96, 128, 160, 202, 254, 380, 508, 762, 1016, 2034, 4068];

        readonly Envelope _env = new();
        bool _enabled, _mode;
        int _period = 4, _timer;
        int _shift = 1;
        public int Length;

        public void SetEnabled(bool on)
        {
            _enabled = on;
            if (!on)
                Length = 0;
        }

        public void Write(int reg, byte v)
        {
            switch (reg)
            {
                case 0:
                    _env.Loop = (v & 0x20) != 0;
                    _env.Constant = (v & 0x10) != 0;
                    _env.Volume = v & 0x0F;
                    break;
                case 2:
                    _mode = (v & 0x80) != 0;
                    _period = Periods[v & 0x0F];
                    break;
                case 3:
                    if (_enabled)
                        Length = LengthTable[v >> 3];
                    _env.Start = true;
                    break;
            }
        }

        public void ClockTimer()
        {
            if (_timer == 0)
            {
                _timer = _period - 1;
                int feedback = (_shift & 1) ^ ((_shift >> (_mode ? 6 : 1)) & 1);
                _shift = (_shift >> 1) | (feedback << 14);
            }
            else
            {
                _timer--;
            }
        }

        public void ClockEnvelope() => _env.Clock();

        public void ClockLength()
        {
            if (!_env.Loop && Length > 0)
                Length--;
        }

        public int Output() => Length == 0 || (_shift & 1) != 0 ? 0 : _env.Output;
    }

    sealed class Dmc
    {
        static readonly ushort[] Rates = [428, 380, 340, 320, 286, 254, 226, 214, 190, 160, 142, 128, 106, 84, 72, 54];

        bool _irqEnabled, _loop;
        int _rate = 428, _timer;
        ushort _sampleAddress = 0xC000;
        int _sampleLength = 1;

        public ushort CurrentAddress;
        public int BytesRemaining;
        public bool Irq;
        public int Output;

        byte _buffer;
        bool _bufferEmpty = true;
        byte _shift;
        int _bitsRemaining = 8;
        bool _silence = true;

        public bool DmaPending => _bufferEmpty && BytesRemaining > 0;

        public void SetEnabled(bool on)
        {
            Irq = false;
            if (!on)
                BytesRemaining = 0;
            else if (BytesRemaining == 0)
                Restart();
        }

        void Restart()
        {
            CurrentAddress = _sampleAddress;
            BytesRemaining = _sampleLength;
        }

        public void Write(int reg, byte v)
        {
            switch (reg)
            {
                case 0:
                    _irqEnabled = (v & 0x80) != 0;
                    _loop = (v & 0x40) != 0;
                    _rate = Rates[v & 0x0F];
                    if (!_irqEnabled)
                        Irq = false;
                    break;
                case 1:
                    Output = v & 0x7F;
                    break;
                case 2:
                    _sampleAddress = (ushort)(0xC000 | (v << 6));
                    break;
                case 3:
                    _sampleLength = (v << 4) | 1;
                    break;
            }
        }

        public void Fill(byte v)
        {
            _buffer = v;
            _bufferEmpty = false;
            CurrentAddress = CurrentAddress == 0xFFFF ? (ushort)0x8000 : (ushort)(CurrentAddress + 1);
            if (--BytesRemaining == 0)
            {
                if (_loop)
                    Restart();
                else if (_irqEnabled)
                    Irq = true;
            }
        }

        public void ClockTimer()
        {
            if (_timer > 0)
            {
                _timer--;
                return;
            }
            _timer = _rate - 1;

            if (!_silence)
            {
                if ((_shift & 1) != 0)
                {
                    if (Output <= 125)
                        Output += 2;
                }
                else if (Output >= 2)
                {
                    Output -= 2;
                }
            }
            _shift >>= 1;

            if (--_bitsRemaining == 0)
            {
                _bitsRemaining = 8;
                if (_bufferEmpty)
                {
                    _silence = true;
                }
                else
                {
                    _silence = false;
                    _shift = _buffer;
                    _bufferEmpty = true;
                }
            }
        }
    }
}
