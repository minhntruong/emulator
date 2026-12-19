namespace NesRef.Core;

// 2C02 PPU, stepped one dot at a time. Background fetches, sprite evaluation and
// sprite pattern fetches happen on the dots real hardware uses, so mapper IRQs that
// watch the PPU address bus (MMC3) see the right A12 edges.
public sealed class Ppu
{
    public const int Width = 256;
    public const int Height = 240;

    readonly Bus _bus;

    // Pixels in MonoGame Color layout (R in the low byte, A in the high byte).
    public readonly uint[] FrameBuffer = new uint[Width * Height];

    public int Scanline = 0;
    public int Dot = 0;
    public long Frame;
    public long TotalDots;
    public bool FrameComplete;

    // Registers
    byte _ctrl, _mask, _status;
    byte _oamAddr;
    readonly byte[] _oam = new byte[256];
    readonly byte[] _palette = new byte[32];
    int _v, _t, _x;
    bool _w;
    byte _readBuffer;
    byte _openBus;
    bool _oddFrame;
    bool _skipDot;
    bool _suppressVbl;

    // Background pipeline
    byte _ntByte, _atByte, _patLo, _patHi;
    ushort _shPatLo, _shPatHi, _shAtLo, _shAtHi;

    // Sprites for the line being drawn
    int _spriteCount;
    bool _spriteZeroInLine;
    readonly byte[] _secOam = new byte[32];
    readonly byte[] _spLo = new byte[8];
    readonly byte[] _spHi = new byte[8];
    readonly byte[] _spAttr = new byte[8];
    readonly byte[] _spX = new byte[8];
    int _evalCount;
    bool _evalZero;

    public Ppu(Bus bus)
    {
        _bus = bus;
        Reset();
    }

    public bool NmiLine => (_status & 0x80) != 0 && (_ctrl & 0x80) != 0;

    bool Rendering => (_mask & 0x18) != 0;

    public void Reset()
    {
        _ctrl = _mask = 0;
        _w = false;
        _readBuffer = 0;
        _oddFrame = false;
        Scanline = 0;
        Dot = 0;
    }

    // ---------------------------------------------------------------- memory

    byte BusRead(int addr)
    {
        addr &= 0x3FFF;
        if (addr >= 0x3F00)
            return _palette[PaletteIndex(addr)];
        return _bus.Mapper.PpuRead(addr);
    }

    void BusWrite(int addr, byte v)
    {
        addr &= 0x3FFF;
        if (addr >= 0x3F00)
            _palette[PaletteIndex(addr)] = (byte)(v & 0x3F);
        else
            _bus.Mapper.PpuWrite(addr, v);
    }

    static int PaletteIndex(int addr)
    {
        addr &= 0x1F;
        if ((addr & 0x13) == 0x10)
            addr &= ~0x10;
        return addr;
    }

    // ---------------------------------------------------------------- CPU interface

    // The PPU data bus latch decays: each bit fades to 0 about 600 ms after it was last driven.
    readonly long[] _openBusStamp = new long[8];
    const long OpenBusDecayDots = 341L * 262 * 36;

    void DriveOpenBus(byte value, byte mask)
    {
        _openBus = (byte)((_openBus & ~mask) | (value & mask));
        for (int i = 0; i < 8; i++)
            if ((mask & (1 << i)) != 0)
                _openBusStamp[i] = TotalDots;
    }

    byte OpenBus()
    {
        for (int i = 0; i < 8; i++)
            if (TotalDots - _openBusStamp[i] > OpenBusDecayDots)
                _openBus &= (byte)~(1 << i);
        return _openBus;
    }

    public byte ReadRegister(int reg)
    {
        switch (reg)
        {
            case 2:
            {
                byte r = (byte)((_status & 0xE0) | (OpenBus() & 0x1F));
                _status &= 0x7F;
                _w = false;
                // Reading on the dot before VBL is set suppresses it (and its NMI) for this frame.
                if (Scanline == 241 && Dot == 1)
                    _suppressVbl = true;
                DriveOpenBus(r, 0xE0);
                return r;
            }
            case 4:
            {
                byte r = _oam[_oamAddr];
                if ((_oamAddr & 3) == 2)
                    r &= 0xE3;
                DriveOpenBus(r, 0xFF);
                return r;
            }
            case 7:
            {
                byte r;
                if ((_v & 0x3FFF) >= 0x3F00)
                {
                    r = (byte)((BusRead(_v) & 0x3F) | (OpenBus() & 0xC0));
                    _readBuffer = BusRead(_v - 0x1000);
                    DriveOpenBus(r, 0x3F);
                }
                else
                {
                    r = _readBuffer;
                    _readBuffer = BusRead(_v);
                    DriveOpenBus(r, 0xFF);
                }
                IncrementVramAddress();
                return r;
            }
            default:
                return OpenBus();
        }
    }

    public void WriteRegister(int reg, byte v)
    {
        DriveOpenBus(v, 0xFF);
        switch (reg)
        {
            case 0:
                _ctrl = v;
                _t = (_t & ~0x0C00) | ((v & 3) << 10);
                break;
            case 1:
                _mask = v;
                break;
            case 3:
                _oamAddr = v;
                break;
            case 4:
                _oam[_oamAddr++] = v;
                break;
            case 5:
                if (!_w)
                {
                    _t = (_t & ~0x001F) | (v >> 3);
                    _x = v & 7;
                }
                else
                {
                    _t = (_t & ~0x73E0) | ((v & 7) << 12) | ((v & 0xF8) << 2);
                }
                _w = !_w;
                break;
            case 6:
                if (!_w)
                {
                    _t = (_t & 0x00FF) | ((v & 0x3F) << 8);
                }
                else
                {
                    _t = (_t & 0x7F00) | v;
                    _v = _t;
                    if (!RenderingFetches)
                        _bus.Mapper.NotifyPpuAddress(_v);
                }
                _w = !_w;
                break;
            case 7:
                BusWrite(_v, v);
                IncrementVramAddress();
                break;
        }
    }

    bool RenderingFetches => Rendering && (Scanline < 240 || Scanline == 261);

    void IncrementVramAddress()
    {
        if (RenderingFetches)
        {
            // During rendering $2007 access glitches into both scroll increments.
            IncrementX();
            IncrementY();
        }
        else
        {
            _v = (_v + ((_ctrl & 0x04) != 0 ? 32 : 1)) & 0x7FFF;
            _bus.Mapper.NotifyPpuAddress(_v);
        }
    }

    public void WriteOamDirect(byte v) => _oam[_oamAddr++] = v;

    // ---------------------------------------------------------------- timing

    public void Step()
    {
        if (Scanline < 240)
        {
            RenderLine(prerender: false);
        }
        else if (Scanline == 241)
        {
            if (Dot == 1)
            {
                if (!_suppressVbl)
                    _status |= 0x80;
                _suppressVbl = false;
                FrameComplete = true;
            }
        }
        else if (Scanline == 261)
        {
            RenderLine(prerender: true);
        }

        TotalDots++;

        // Odd frames skip the last dot of the pre-render line while rendering is on.
        // The skip is decided a dot early, so enabling rendering on dot 339 is too late.
        if (Scanline == 261 && Dot == 338)
            _skipDot = _oddFrame && Rendering;
        if (Scanline == 261 && Dot == 339 && _skipDot)
        {
            Dot = 0;
            Scanline = 0;
            _oddFrame = !_oddFrame;
            Frame++;
            return;
        }

        if (++Dot > 340)
        {
            Dot = 0;
            if (++Scanline > 261)
            {
                Scanline = 0;
                _oddFrame = !_oddFrame;
                Frame++;
            }
        }
    }

    void RenderLine(bool prerender)
    {
        int dot = Dot;

        if (prerender && dot == 1)
            _status &= 0x1F;

        if (Rendering)
        {
            if ((dot >= 2 && dot <= 257) || (dot >= 321 && dot <= 337))
            {
                ShiftBackground();
                switch ((dot - 1) & 7)
                {
                    case 0:
                        LoadBackgroundShifters();
                        _ntByte = BusRead(0x2000 | (_v & 0x0FFF));
                        break;
                    case 2:
                    {
                        int at = BusRead(0x23C0 | (_v & 0x0C00) | ((_v >> 4) & 0x38) | ((_v >> 2) & 0x07));
                        if ((_v & 0x40) != 0)
                            at >>= 4;
                        if ((_v & 0x02) != 0)
                            at >>= 2;
                        _atByte = (byte)(at & 3);
                        break;
                    }
                    case 4:
                        _patLo = BusRead(BackgroundTable + _ntByte * 16 + ((_v >> 12) & 7));
                        break;
                    case 6:
                        _patHi = BusRead(BackgroundTable + _ntByte * 16 + ((_v >> 12) & 7) + 8);
                        break;
                    case 7:
                        IncrementX();
                        break;
                }
            }

            if (dot == 256)
                IncrementY();

            if (dot == 257)
            {
                LoadBackgroundShifters();
                _v = (_v & ~0x041F) | (_t & 0x041F);
            }

            if (prerender && dot >= 280 && dot <= 304)
                _v = (_v & ~0x7BE0) | (_t & 0x7BE0);

            if (dot == 338 || dot == 340)
                _ntByte = BusRead(0x2000 | (_v & 0x0FFF));

            if (dot >= 257 && dot <= 320)
            {
                _oamAddr = 0;
                if (dot == 257)
                {
                    if (prerender)
                    {
                        _evalCount = 0;
                        _evalZero = false;
                    }
                    else
                    {
                        EvaluateSprites();
                    }
                }
                FetchSprites(dot - 257);
            }
        }
        else if (dot == 257)
        {
            _spriteCount = 0;
        }

        if (!prerender && dot >= 1 && dot <= 256)
            RenderPixel(dot - 1);
    }

    int BackgroundTable => (_ctrl & 0x10) != 0 ? 0x1000 : 0;
    int SpriteTable => (_ctrl & 0x08) != 0 ? 0x1000 : 0;
    int SpriteHeight => (_ctrl & 0x20) != 0 ? 16 : 8;

    void ShiftBackground()
    {
        _shPatLo <<= 1;
        _shPatHi <<= 1;
        _shAtLo <<= 1;
        _shAtHi <<= 1;
    }

    void LoadBackgroundShifters()
    {
        _shPatLo = (ushort)((_shPatLo & 0xFF00) | _patLo);
        _shPatHi = (ushort)((_shPatHi & 0xFF00) | _patHi);
        _shAtLo = (ushort)((_shAtLo & 0xFF00) | ((_atByte & 1) != 0 ? 0xFF : 0));
        _shAtHi = (ushort)((_shAtHi & 0xFF00) | ((_atByte & 2) != 0 ? 0xFF : 0));
    }

    void IncrementX()
    {
        if ((_v & 0x001F) == 31)
        {
            _v &= ~0x001F;
            _v ^= 0x0400;
        }
        else
        {
            _v++;
        }
    }

    void IncrementY()
    {
        if ((_v & 0x7000) != 0x7000)
        {
            _v += 0x1000;
            return;
        }

        _v &= ~0x7000;
        int y = (_v & 0x03E0) >> 5;
        if (y == 29)
        {
            y = 0;
            _v ^= 0x0800;
        }
        else if (y == 31)
        {
            y = 0;
        }
        else
        {
            y++;
        }
        _v = (_v & ~0x03E0) | (y << 5);
    }

    // ---------------------------------------------------------------- sprites

    // Selects the sprites for the next line (done in one go at dot 257, including the overflow bug).
    void EvaluateSprites()
    {
        int height = SpriteHeight;
        int line = Scanline;
        int count = 0;
        int n = 0;
        _evalZero = false;

        for (; n < 64 && count < 8; n++)
        {
            int y = _oam[n * 4];
            int row = line - y;
            if (row >= 0 && row < height)
            {
                if (n == 0)
                    _evalZero = true;
                for (int i = 0; i < 4; i++)
                    _secOam[count * 4 + i] = _oam[n * 4 + i];
                count++;
            }
        }

        // Hardware overflow check: after 8 hits the byte index m increments along with n.
        int m = 0;
        while (n < 64)
        {
            int y = _oam[n * 4 + m];
            int row = line - y;
            if (row >= 0 && row < height)
            {
                _status |= 0x20;
                break;
            }
            n++;
            m = (m + 1) & 3;
        }

        _evalCount = count;
    }

    // Eight 8-dot slots across dots 257-320: two garbage nametable reads, then the pattern pair.
    void FetchSprites(int offset)
    {
        int slot = offset >> 3;
        int phase = offset & 7;

        if (phase == 0 || phase == 2)
        {
            BusRead(0x2000 | (_v & 0x0FFF));
            return;
        }
        if (phase != 4 && phase != 6)
            return;

        int y, tile, attr, x;
        if (slot < _evalCount)
        {
            y = _secOam[slot * 4];
            tile = _secOam[slot * 4 + 1];
            attr = _secOam[slot * 4 + 2];
            x = _secOam[slot * 4 + 3];
        }
        else
        {
            y = 0xFF;
            tile = 0xFF;
            attr = 0;
            x = 0xFF;
        }

        int height = SpriteHeight;
        int row = (Scanline - y) & (height - 1);
        if ((attr & 0x80) != 0)
            row = height - 1 - row;

        int addr;
        if (height == 16)
        {
            int table = (tile & 1) * 0x1000;
            int index = tile & 0xFE;
            if (row >= 8)
            {
                index++;
                row -= 8;
            }
            addr = table + index * 16 + row;
        }
        else
        {
            addr = SpriteTable + tile * 16 + row;
        }

        if (phase == 4)
        {
            byte lo = BusRead(addr);
            _spLo[slot] = (attr & 0x40) != 0 ? Reverse(lo) : lo;
        }
        else
        {
            byte hi = BusRead(addr + 8);
            _spHi[slot] = (attr & 0x40) != 0 ? Reverse(hi) : hi;
            _spAttr[slot] = (byte)attr;
            _spX[slot] = (byte)x;

            if (slot == 7)
            {
                _spriteCount = _evalCount;
                _spriteZeroInLine = _evalZero;
            }
        }
    }

    static byte Reverse(byte b)
    {
        b = (byte)((b & 0xF0) >> 4 | (b & 0x0F) << 4);
        b = (byte)((b & 0xCC) >> 2 | (b & 0x33) << 2);
        b = (byte)((b & 0xAA) >> 1 | (b & 0x55) << 1);
        return b;
    }

    // ---------------------------------------------------------------- output

    void RenderPixel(int x)
    {
        int color;

        if (!Rendering)
        {
            // With rendering off, a palette address in v shows that colour (the "background palette hack").
            color = (_v & 0x3F00) == 0x3F00 ? _palette[PaletteIndex(_v)] : _palette[0];
        }
        else
        {
            int bgPixel = 0, bgPalette = 0;
            if ((_mask & 0x08) != 0 && (x >= 8 || (_mask & 0x02) != 0))
            {
                int bit = 15 - _x;
                bgPixel = ((_shPatHi >> bit) & 1) << 1 | ((_shPatLo >> bit) & 1);
                bgPalette = ((_shAtHi >> bit) & 1) << 1 | ((_shAtLo >> bit) & 1);
            }

            int spPixel = 0, spPalette = 0;
            bool spBehind = false, spZero = false;
            if ((_mask & 0x10) != 0 && (x >= 8 || (_mask & 0x04) != 0))
            {
                for (int i = 0; i < _spriteCount; i++)
                {
                    int off = x - _spX[i];
                    if ((uint)off > 7)
                        continue;
                    int bit = 7 - off;
                    int p = ((_spHi[i] >> bit) & 1) << 1 | ((_spLo[i] >> bit) & 1);
                    if (p == 0)
                        continue;
                    spPixel = p;
                    spPalette = (_spAttr[i] & 3) + 4;
                    spBehind = (_spAttr[i] & 0x20) != 0;
                    spZero = i == 0 && _spriteZeroInLine;
                    break;
                }
            }

            int index;
            if (bgPixel == 0)
            {
                index = spPixel == 0 ? 0 : spPalette << 2 | spPixel;
            }
            else if (spPixel == 0)
            {
                index = bgPalette << 2 | bgPixel;
            }
            else
            {
                if (spZero && x != 255)
                    _status |= 0x40;
                index = spBehind ? bgPalette << 2 | bgPixel : spPalette << 2 | spPixel;
            }

            color = _palette[index];
        }

        if ((_mask & 0x01) != 0)
            color &= 0x30;

        FrameBuffer[Scanline * Width + x] = NesPalette.Colors[(_mask >> 5) << 6 | color];
    }
}
