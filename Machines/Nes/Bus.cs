using System;

namespace Nes;

public sealed class Bus
{
    public byte Read(ushort address)
    {
        // Route RAM, PPU registers ($2000-$2007), APU/IO ($4000-$4017), cartridge PRG-ROM
        return 0xEA; // NOP
    }

    public void Write(ushort address, byte value)
    {
        // Route RAM, PPU registers, APU/sound chip, cartridge
    }
}