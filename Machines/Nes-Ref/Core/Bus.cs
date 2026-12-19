namespace NesRef.Core;

// CPU address space and the wiring between the chips.
public sealed class Bus
{
    public readonly byte[] Ram = new byte[0x800];
    public readonly Controller Pad1 = new();
    public readonly Controller Pad2 = new();

    public Cpu Cpu = null!;
    public Ppu Ppu = null!;
    public Apu Apu = null!;
    public Mapper Mapper = null!;

    // Page written to $4014, or -1 when no OAM DMA is pending.
    public int OamDmaPage = -1;

    public byte OpenBus;

    public bool IrqLine => Apu.IrqLine || Mapper.IrqActive;

    // A CPU cycle is 12 master clocks and a PPU dot is 4 (NTSC).
    long _masterClock;
    long _ppuClock;

    // First part of a CPU cycle, up to the bus access (5 master clocks for reads, 7 for writes).
    public void BeginCycle(bool read)
    {
        _masterClock += read ? 5 : 7;
        RunPpu();
        Apu.Clock();
        Mapper.CpuClock();
    }

    // From the access to the NMI sampling point (9 master clocks into the cycle).
    public void MidCycle(bool read)
    {
        _masterClock += read ? 4 : 2;
        RunPpu();
    }

    // Rest of the CPU cycle.
    public void EndCycle()
    {
        _masterClock += 3;
        RunPpu();
    }

    void RunPpu()
    {
        while (_ppuClock + 4 <= _masterClock)
        {
            Ppu.Step();
            _ppuClock += 4;
        }
    }

    public byte Read(ushort addr)
    {
        byte v;
        if (addr < 0x2000)
        {
            v = Ram[addr & 0x7FF];
        }
        else if (addr < 0x4000)
        {
            v = Ppu.ReadRegister(addr & 7);
        }
        else if (addr == 0x4015)
        {
            // $4015 is internal to the 2A03 and does not drive the external data bus.
            return (byte)((Apu.ReadStatus() & ~0x20) | (OpenBus & 0x20));
        }
        else if (addr == 0x4016)
        {
            v = (byte)((OpenBus & 0xE0) | Pad1.Read());
        }
        else if (addr == 0x4017)
        {
            v = (byte)((OpenBus & 0xE0) | Pad2.Read());
        }
        else if (addr < 0x4020)
        {
            v = OpenBus;
        }
        else
        {
            v = Mapper.CpuRead(addr);
        }

        OpenBus = v;
        return v;
    }

    public void Write(ushort addr, byte v)
    {
        OpenBus = v;

        if (addr < 0x2000)
        {
            Ram[addr & 0x7FF] = v;
        }
        else if (addr < 0x4000)
        {
            Ppu.WriteRegister(addr & 7, v);
        }
        else if (addr == 0x4014)
        {
            OamDmaPage = v;
        }
        else if (addr == 0x4016)
        {
            Pad1.Write(v);
            Pad2.Write(v);
        }
        else if (addr < 0x4018)
        {
            Apu.WriteRegister(addr, v);
        }
        else if (addr >= 0x4020)
        {
            Mapper.CpuWrite(addr, v);
        }
    }

    // Side-effect free read for debuggers and test harnesses.
    public byte Peek(ushort addr)
    {
        if (addr < 0x2000)
            return Ram[addr & 0x7FF];
        if (addr >= 0x6000)
            return Mapper.CpuRead(addr);
        return 0;
    }
}
