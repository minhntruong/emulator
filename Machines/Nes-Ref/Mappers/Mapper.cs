using NesRef.Core;

namespace NesRef.Mappers;

// Base cartridge board: PRG/CHR banking in 8 KB / 1 KB windows, PRG RAM at $6000 and
// nametable mirroring over the console's 2 KB CIRAM (4 KB when the board supplies four-screen VRAM).
public abstract class Mapper
{
    protected readonly Cartridge Cart;
    protected readonly byte[] Prg;
    protected readonly byte[] Chr;

    public readonly byte[] PrgRam;
    protected readonly byte[] Vram = new byte[0x1000];

    public Mirroring Mirroring;
    public Bus Bus = null!;

    readonly int[] _prgMap = new int[4];
    readonly int[] _chrMap = new int[8];

    protected Mapper(Cartridge cart)
    {
        Cart = cart;
        Prg = cart.Prg;
        Chr = cart.Chr;
        PrgRam = new byte[Math.Max(0x2000, cart.PrgRamSize)];
        Mirroring = cart.Mirroring;

        if (cart.Trainer is { } trainer)
            trainer.CopyTo(PrgRam, 0x1000);

        SetPrg32k(0);
        SetChr8k(0);
    }

    public virtual string Name => GetType().Name;

    public virtual bool IrqActive => false;

    public virtual void CpuClock() { }

    // The PPU address bus changed outside a rendering fetch ($2006 writes, $2007 accesses).
    public virtual void NotifyPpuAddress(int addr) { }

    // ---------------------------------------------------------------- banking

    protected int PrgBanks8k => Prg.Length / 0x2000;

    protected void SetPrg8k(int slot, int bank)
    {
        int count = Math.Max(1, Prg.Length / 0x2000);
        bank %= count;
        if (bank < 0)
            bank += count;
        _prgMap[slot] = bank * 0x2000 % Prg.Length;
    }

    protected void SetPrg16k(int slot, int bank)
    {
        if (Prg.Length < 0x4000)
        {
            SetPrg8k(slot * 2, 0);
            SetPrg8k(slot * 2 + 1, 0);
            return;
        }
        int count = Prg.Length / 0x4000;
        bank %= count;
        if (bank < 0)
            bank += count;
        SetPrg8k(slot * 2, bank * 2);
        SetPrg8k(slot * 2 + 1, bank * 2 + 1);
    }

    protected void SetPrg32k(int bank)
    {
        int count = Math.Max(1, Prg.Length / 0x8000);
        bank %= count;
        if (bank < 0)
            bank += count;
        for (int i = 0; i < 4; i++)
            SetPrg8k(i, bank * 4 + i);
    }

    protected void SetChr1k(int slot, int bank)
    {
        int count = Math.Max(1, Chr.Length / 0x400);
        bank %= count;
        if (bank < 0)
            bank += count;
        _chrMap[slot] = bank * 0x400;
    }

    protected void SetChr2k(int slot, int bank)
    {
        SetChr1k(slot * 2, bank * 2);
        SetChr1k(slot * 2 + 1, bank * 2 + 1);
    }

    protected void SetChr4k(int slot, int bank)
    {
        for (int i = 0; i < 4; i++)
            SetChr1k(slot * 4 + i, bank * 4 + i);
    }

    protected void SetChr8k(int bank)
    {
        for (int i = 0; i < 8; i++)
            SetChr1k(i, bank * 8 + i);
    }

    // ---------------------------------------------------------------- CPU side ($4020-$FFFF)

    public virtual byte CpuRead(ushort addr)
    {
        if (addr >= 0x8000)
            return Prg[_prgMap[(addr >> 13) & 3] + (addr & 0x1FFF)];
        if (addr >= 0x6000)
            return PrgRam[(addr - 0x6000) % PrgRam.Length];
        return Bus.OpenBus;
    }

    public virtual void CpuWrite(ushort addr, byte v)
    {
        if (addr >= 0x6000 && addr < 0x8000)
            PrgRam[(addr - 0x6000) % PrgRam.Length] = v;
    }

    // ---------------------------------------------------------------- PPU side ($0000-$3EFF)

    public virtual byte PpuRead(int addr)
    {
        if (addr < 0x2000)
            return Chr[_chrMap[addr >> 10] + (addr & 0x3FF)];
        return Vram[NametableIndex(addr)];
    }

    public virtual void PpuWrite(int addr, byte v)
    {
        if (addr < 0x2000)
        {
            if (Cart.ChrIsRam)
                Chr[_chrMap[addr >> 10] + (addr & 0x3FF)] = v;
        }
        else
        {
            Vram[NametableIndex(addr)] = v;
        }
    }

    protected int NametableIndex(int addr)
    {
        int table = (addr >> 10) & 3;
        int page = Mirroring switch
        {
            Mirroring.Horizontal => table >> 1,
            Mirroring.Vertical => table & 1,
            Mirroring.SingleLower => 0,
            Mirroring.SingleUpper => 1,
            _ => table,
        };
        return page << 10 | (addr & 0x3FF);
    }
}
