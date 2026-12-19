using NesRef.Core;

namespace NesRef.Mappers;

public static class MapperFactory
{
    public static Mapper Create(Cartridge cart) => cart.MapperId switch
    {
        0 => new Nrom(cart),
        1 => new Mmc1(cart),
        2 => new UxRom(cart),
        3 => new CnRom(cart),
        4 => new Mmc3(cart),
        7 => new AxRom(cart),
        9 => new Mmc2(cart, mmc4: false),
        10 => new Mmc2(cart, mmc4: true),
        11 => new ColorDreams(cart),
        66 => new GxRom(cart),
        71 => new Camerica(cart),
        _ => throw new NotSupportedException($"Mapper {cart.MapperId} is not supported."),
    };
}

// Mapper 0
public sealed class Nrom(Cartridge cart) : Mapper(cart)
{
    public override string Name => "NROM";
}

// Mapper 1: serial shift register, PRG/CHR mode control, switchable mirroring.
public sealed class Mmc1 : Mapper
{
    int _shift = 0x10;
    int _control = 0x0C;
    int _chr0, _chr1, _prg;
    long _lastWriteCycle = -10;

    public Mmc1(Cartridge cart) : base(cart) => Update();

    public override string Name => "MMC1";

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr < 0x8000)
        {
            if ((_prg & 0x10) == 0 || addr < 0x6000)
                base.CpuWrite(addr, v);
            return;
        }

        // Writes on consecutive cycles (the double write of RMW instructions) are ignored.
        long cycle = Bus.Cpu.Cycles;
        bool consecutive = cycle - _lastWriteCycle < 2;
        _lastWriteCycle = cycle;
        if (consecutive)
            return;

        if ((v & 0x80) != 0)
        {
            _shift = 0x10;
            _control |= 0x0C;
            Update();
            return;
        }

        bool full = (_shift & 1) != 0;
        _shift = (_shift >> 1) | ((v & 1) << 4);
        if (!full)
            return;

        switch ((addr >> 13) & 3)
        {
            case 0: _control = _shift; break;
            case 1: _chr0 = _shift; break;
            case 2: _chr1 = _shift; break;
            case 3: _prg = _shift; break;
        }
        _shift = 0x10;
        Update();
    }

    public override byte CpuRead(ushort addr)
    {
        if (addr >= 0x6000 && addr < 0x8000 && (_prg & 0x10) != 0)
            return Bus.OpenBus;
        return base.CpuRead(addr);
    }

    void Update()
    {
        Mirroring = (_control & 3) switch
        {
            0 => Mirroring.SingleLower,
            1 => Mirroring.SingleUpper,
            2 => Mirroring.Vertical,
            _ => Mirroring.Horizontal,
        };

        // SUROM/SXROM: CHR bank bit 4 selects the 256 KB PRG half.
        int outer = Prg.Length > 0x40000 ? (_chr0 & 0x10) : 0;
        int bank = (_prg & 0x0F) | outer;

        switch ((_control >> 2) & 3)
        {
            case 0:
            case 1:
                SetPrg16k(0, bank & ~1);
                SetPrg16k(1, bank | 1);
                break;
            case 2:
                SetPrg16k(0, outer);
                SetPrg16k(1, bank);
                break;
            case 3:
                SetPrg16k(0, bank);
                SetPrg16k(1, outer | 0x0F);
                break;
        }

        if ((_control & 0x10) == 0)
        {
            SetChr4k(0, _chr0 & 0x1E);
            SetChr4k(1, (_chr0 & 0x1E) | 1);
        }
        else
        {
            SetChr4k(0, _chr0);
            SetChr4k(1, _chr1);
        }
    }
}

// Mapper 2: 16 KB switchable at $8000, last bank fixed.
public sealed class UxRom : Mapper
{
    public UxRom(Cartridge cart) : base(cart)
    {
        SetPrg16k(0, 0);
        SetPrg16k(1, -1);
    }

    public override string Name => "UxROM";

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr >= 0x8000)
            SetPrg16k(0, v);
        else
            base.CpuWrite(addr, v);
    }
}

// Mapper 3: 8 KB CHR switching.
public sealed class CnRom(Cartridge cart) : Mapper(cart)
{
    public override string Name => "CNROM";

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr >= 0x8000)
            SetChr8k(v);
        else
            base.CpuWrite(addr, v);
    }
}

// Mapper 7: 32 KB PRG switching with single-screen mirroring.
public sealed class AxRom : Mapper
{
    public AxRom(Cartridge cart) : base(cart) => Mirroring = Mirroring.SingleLower;

    public override string Name => "AxROM";

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr >= 0x8000)
        {
            SetPrg32k(v & 0x0F);
            Mirroring = (v & 0x10) != 0 ? Mirroring.SingleUpper : Mirroring.SingleLower;
        }
        else
        {
            base.CpuWrite(addr, v);
        }
    }
}

// Mapper 11
public sealed class ColorDreams(Cartridge cart) : Mapper(cart)
{
    public override string Name => "Color Dreams";

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr >= 0x8000)
        {
            SetPrg32k(v & 0x03);
            SetChr8k(v >> 4);
        }
        else
        {
            base.CpuWrite(addr, v);
        }
    }
}

// Mapper 66
public sealed class GxRom(Cartridge cart) : Mapper(cart)
{
    public override string Name => "GxROM";

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr >= 0x8000)
        {
            SetPrg32k((v >> 4) & 0x03);
            SetChr8k(v & 0x03);
        }
        else
        {
            base.CpuWrite(addr, v);
        }
    }
}

// Mapper 71: UxROM-like, with single-screen control on Fire Hawk.
public sealed class Camerica : Mapper
{
    public Camerica(Cartridge cart) : base(cart)
    {
        SetPrg16k(0, 0);
        SetPrg16k(1, -1);
    }

    public override string Name => "Camerica";

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr >= 0xC000)
            SetPrg16k(0, v);
        else if (addr >= 0x8000 && addr < 0xA000 && Cart.SubMapper == 1)
            Mirroring = (v & 0x10) != 0 ? Mirroring.SingleUpper : Mirroring.SingleLower;
        else if (addr < 0x8000)
            base.CpuWrite(addr, v);
    }
}

// Mappers 9 (MMC2) and 10 (MMC4): CHR banks chosen by latches tripped by tile $FD/$FE fetches.
public sealed class Mmc2 : Mapper
{
    readonly bool _mmc4;
    int _fd0, _fe0, _fd1, _fe1;
    bool _latch0Fe = true, _latch1Fe = true;

    public Mmc2(Cartridge cart, bool mmc4) : base(cart)
    {
        _mmc4 = mmc4;
        if (mmc4)
        {
            SetPrg16k(0, 0);
            SetPrg16k(1, -1);
        }
        else
        {
            SetPrg8k(0, 0);
            SetPrg8k(1, -3);
            SetPrg8k(2, -2);
            SetPrg8k(3, -1);
        }
        UpdateChr();
    }

    public override string Name => _mmc4 ? "MMC4" : "MMC2";

    public override void CpuWrite(ushort addr, byte v)
    {
        switch (addr >> 12)
        {
            case 0xA:
                if (_mmc4)
                    SetPrg16k(0, v & 0x0F);
                else
                    SetPrg8k(0, v & 0x0F);
                break;
            case 0xB: _fd0 = v & 0x1F; UpdateChr(); break;
            case 0xC: _fe0 = v & 0x1F; UpdateChr(); break;
            case 0xD: _fd1 = v & 0x1F; UpdateChr(); break;
            case 0xE: _fe1 = v & 0x1F; UpdateChr(); break;
            case 0xF: Mirroring = (v & 1) != 0 ? Mirroring.Horizontal : Mirroring.Vertical; break;
            default:
                if (addr < 0x8000)
                    base.CpuWrite(addr, v);
                break;
        }
    }

    public override byte PpuRead(int addr)
    {
        byte v = base.PpuRead(addr);
        if (addr >= 0x2000)
            return v;

        int masked = addr & 0x1FF8;
        bool exact0 = _mmc4 ? masked == 0x0FD8 || masked == 0x0FE8 : addr == 0x0FD8 || addr == 0x0FE8;

        if (exact0)
        {
            _latch0Fe = (addr & 0x0FF0) == 0x0FE0;
            UpdateChr();
        }
        else if (masked == 0x1FD8 || masked == 0x1FE8)
        {
            _latch1Fe = masked == 0x1FE8;
            UpdateChr();
        }
        return v;
    }

    void UpdateChr()
    {
        SetChr4k(0, _latch0Fe ? _fe0 : _fd0);
        SetChr4k(1, _latch1Fe ? _fe1 : _fd1);
    }
}

// Mapper 4: 8 KB PRG / 1-2 KB CHR banking and a scanline counter clocked by PPU A12 rising edges.
public sealed class Mmc3 : Mapper
{
    readonly int[] _regs = [0, 2, 4, 5, 6, 7, 0, 1];
    int _select;
    bool _prgMode, _chrMode;

    int _irqLatch, _irqCounter;
    bool _irqReload, _irqEnabled, _irq;

    bool _a12;
    long _a12LowSince;

    public Mmc3(Cartridge cart) : base(cart) => Update();

    public override string Name => "MMC3";

    public override bool IrqActive => _irq;

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr < 0x8000)
        {
            base.CpuWrite(addr, v);
            return;
        }

        switch (addr & 0xE001)
        {
            case 0x8000:
                _select = v & 7;
                _prgMode = (v & 0x40) != 0;
                _chrMode = (v & 0x80) != 0;
                Update();
                break;
            case 0x8001:
                _regs[_select] = v;
                Update();
                break;
            case 0xA000:
                if (Cart.Mirroring != Mirroring.FourScreen)
                    Mirroring = (v & 1) != 0 ? Mirroring.Horizontal : Mirroring.Vertical;
                break;
            case 0xA001:
                break;
            case 0xC000:
                _irqLatch = v;
                break;
            case 0xC001:
                _irqCounter = 0;
                _irqReload = true;
                break;
            case 0xE000:
                _irqEnabled = false;
                _irq = false;
                break;
            case 0xE001:
                _irqEnabled = true;
                break;
        }
    }

    public override byte PpuRead(int addr)
    {
        TrackA12(addr);
        return base.PpuRead(addr);
    }

    public override void NotifyPpuAddress(int addr) => TrackA12(addr);

    void TrackA12(int addr)
    {
        bool a12 = (addr & 0x1000) != 0;
        if (a12 != _a12)
        {
            long now = Bus.Ppu.TotalDots;
            if (a12)
            {
                // M2 filter: A12 must have been low for a few CPU cycles to count as an edge.
                if (now - _a12LowSince >= 10)
                    ClockCounter();
            }
            else
            {
                _a12LowSince = now;
            }
            _a12 = a12;
        }
    }

    void ClockCounter()
    {
        if (_irqCounter == 0 || _irqReload)
        {
            _irqCounter = _irqLatch;
            _irqReload = false;
        }
        else
        {
            _irqCounter--;
        }

        if (_irqCounter == 0 && _irqEnabled)
            _irq = true;
    }

    void Update()
    {
        if (_prgMode)
        {
            SetPrg8k(0, -2);
            SetPrg8k(2, _regs[6] & 0x3F);
        }
        else
        {
            SetPrg8k(0, _regs[6] & 0x3F);
            SetPrg8k(2, -2);
        }
        SetPrg8k(1, _regs[7] & 0x3F);
        SetPrg8k(3, -1);

        int lo = _chrMode ? 4 : 0;
        int hi = _chrMode ? 0 : 4;
        SetChr1k(lo + 0, _regs[0] & 0xFE);
        SetChr1k(lo + 1, _regs[0] | 1);
        SetChr1k(lo + 2, _regs[1] & 0xFE);
        SetChr1k(lo + 3, _regs[1] | 1);
        SetChr1k(hi + 0, _regs[2]);
        SetChr1k(hi + 1, _regs[3]);
        SetChr1k(hi + 2, _regs[4]);
        SetChr1k(hi + 3, _regs[5]);
    }
}
