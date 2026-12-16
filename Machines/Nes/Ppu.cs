using System;

namespace Nes;

public sealed class Ppu
{
    public int Scanline { get; private set; } // NTSC: 0..261 (241 = VBlank start, 261 = pre-render)
    public int Dot { get; private set; }      // 0..340 per scanline

    // Latched NMI signal sampled by Machine / Cpu
    public bool NmiAsserted { get; private set; }

    public void TickDot()
    { 
    }
}