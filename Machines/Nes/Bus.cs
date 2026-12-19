using Claude6502;

namespace Nes;

/// <summary>The CPU calls Read or Write once for every cycle it is not held by RDY.</summary>
public sealed class Bus(Ppu ppu, Apu apu, OamDma oamDma) : IBus
{
    public byte Read(ushort address)
    {
        // PPU registers, mirrored every 8 bytes up to $3FFF
        if (address is >= 0x2000 and < 0x4000 && (address & 7) == 4)
            return ppu.ReadOamData();

        // APU status: for now only bit 4, DMC sample bytes remain
        if (address == 0x4015)
            return apu.ReadStatus();

        // To do: RAM, the other PPU registers, APU/IO ($4000-$4017), cartridge PRG-ROM
        return 0xEA; // NOP
    }

    public void Write(ushort address, byte value)
    {
        if (address is >= 0x2000 and < 0x4000)
        {
            // PPU
            switch (address & 7)
            {
                case 3: ppu.OamAddress = value; return;
                case 4: ppu.WriteOamData(value); return;
            }
        }
        else if (address == 0x4014)
        {
            // OAM DMA Control Register
            oamDma.Start(value);
            return;
        }
        else if (address is 0x4010 or 0x4012 or 0x4013 or 0x4015)
        {
            // DMC DMA
            // DMC rate and loop, sample address, sample length, and enable
            apu.WriteRegister(address, value);
            return;
        }

        // To do: RAM, the other PPU registers, APU/sound chip, cartridge
    }
}