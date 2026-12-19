using System;

namespace Nes;

public sealed class Ppu
{
    public int Scanline { get; private set; } // NTSC: 0..261 (241 = VBlank start, 261 = pre-render)
    public int Dot { get; private set; }      // 0..340 per scanline

    // Latched NMI signal sampled by Machine / Cpu
    public bool NmiAsserted { get; private set; }

    // Object attribute memory: 64 sprites of 4 bytes (Y, tile, attributes, X).
    public byte[] Oam { get; } = new byte[256];

    // OAMADDR ($2003): where the next $2004 access goes.
    public byte OamAddress { get; set; }

    // $2004 read. (While rendering it returns what sprite evaluation is reading: not emulated.)
    public byte ReadOamData() => Oam[OamAddress];

    // $2004 write, also used by OAM DMA. (While rendering it corrupts OAM instead: not emulated.)
    public void WriteOamData(byte value) => Oam[OamAddress++] = value;

    public void TickDot()
    { 
    }
}