namespace NesRef.Core;

// Ricoh 2A03 CPU core (6502 without decimal mode).
// Every bus access is one CPU cycle, and each cycle advances the PPU and APU,
// so the timing of reads and writes within an instruction is cycle-accurate.
// Interrupts are polled on the penultimate cycle of each instruction.
public sealed class Cpu
{
    const byte FlagC = 0x01, FlagZ = 0x02, FlagI = 0x04, FlagD = 0x08,
               FlagB = 0x10, FlagU = 0x20, FlagV = 0x40, FlagN = 0x80;

    readonly Bus _bus;

    public byte A, X, Y, S, P;
    public ushort PC;
    public long Cycles;
    public bool Jammed;

    bool _prevNmiLine, _nmiEdge, _irqLine, _needNmi, _prevNeedNmi, _runIrq, _prevRunIrq;

    public Cpu(Bus bus) => _bus = bus;

    public void Reset(bool powerOn)
    {
        if (powerOn)
        {
            A = X = Y = 0;
            S = 0xFD;
            P = FlagI | FlagU;
        }
        else
        {
            S -= 3;
            P |= FlagI;
        }

        Jammed = false;
        _needNmi = _prevNeedNmi = _runIrq = _prevRunIrq = false;
        PC = (ushort)(_bus.Read(0xFFFC) | _bus.Read(0xFFFD) << 8);
        for (int i = 0; i < 7; i++)
            DummyCycle();
    }

    // ---------------------------------------------------------------- bus

    // Each CPU cycle is 12 master clocks (3 PPU dots). Reads happen 5 master clocks into the
    // cycle and writes 7 in, so the PPU is part-way through the cycle at the moment of access.
    void DummyCycle()
    {
        Cycles++;
        _bus.BeginCycle(read: true);
        _bus.MidCycle(read: true);
        SampleNmi();
        _bus.EndCycle();
        Poll();
    }

    byte Read(int addr)
    {
        if (_bus.Apu.DmcDmaPending)
            DmcDma();
        return RawRead(addr);
    }

    byte RawRead(int addr)
    {
        Cycles++;
        _bus.BeginCycle(read: true);
        byte v = _bus.Read((ushort)addr);
        _bus.MidCycle(read: true);
        SampleNmi();
        _bus.EndCycle();
        Poll();
        return v;
    }

    void Write(int addr, byte v)
    {
        RawWrite(addr, v);
        if (_bus.OamDmaPage >= 0)
        {
            // The interrupt poll for this instruction happened before the DMA halted the CPU;
            // anything raised during the DMA is seen after the next instruction.
            bool runIrq = _prevRunIrq, needNmi = _prevNeedNmi;
            OamDma();
            _prevRunIrq = runIrq;
            _prevNeedNmi = needNmi;
        }
    }

    void RawWrite(int addr, byte v)
    {
        Cycles++;
        _bus.BeginCycle(read: false);
        _bus.Write((ushort)addr, v);
        _bus.MidCycle(read: false);
        SampleNmi();
        _bus.EndCycle();
        Poll();
    }

    // The interrupt lines are sampled two PPU dots into the cycle.
    void SampleNmi()
    {
        bool nmi = _bus.Ppu.NmiLine;
        if (nmi && !_prevNmiLine)
            _nmiEdge = true;
        _prevNmiLine = nmi;
        _irqLine = _bus.IrqLine;
    }

    // End of cycle: the detected edge and the IRQ level become visible to the next poll.
    void Poll()
    {
        _prevNeedNmi = _needNmi;
        if (_nmiEdge)
        {
            _needNmi = true;
            _nmiEdge = false;
        }

        _prevRunIrq = _runIrq;
        _runIrq = _irqLine && (P & FlagI) == 0;
    }

    void OamDma()
    {
        int page = _bus.OamDmaPage << 8;
        _bus.OamDmaPage = -1;

        DummyCycle();
        if ((Cycles & 1) != 0)
            DummyCycle();

        for (int i = 0; i < 256; i++)
        {
            byte v = RawRead(page | i);
            RawWrite(0x2004, v);
        }
    }

    void DmcDma()
    {
        // Halt, dummy and alignment cycles, then the sample fetch.
        DummyCycle();
        DummyCycle();
        if ((Cycles & 1) != 0)
            DummyCycle();

        byte v = RawRead(_bus.Apu.DmcAddress);
        _bus.Apu.DmcFill(v);
    }

    void Push(byte v)
    {
        Write(0x100 | S, v);
        S--;
    }

    byte Pull()
    {
        S++;
        return Read(0x100 | S);
    }

    // ---------------------------------------------------------------- execution

    public void Step()
    {
        if (Jammed)
        {
            DummyCycle();
            return;
        }

        byte op = Read(PC++);
        Execute(op);

        if (_prevRunIrq || _prevNeedNmi)
            Interrupt();
    }

    void Interrupt()
    {
        Read(PC);
        Read(PC);
        Push((byte)(PC >> 8));
        Push((byte)PC);

        int vector;
        if (_needNmi)
        {
            _needNmi = false;
            vector = 0xFFFA;
        }
        else
        {
            vector = 0xFFFE;
        }

        Push((byte)((P | FlagU) & ~FlagB));
        P |= FlagI;
        PC = (ushort)(Read(vector) | Read(vector + 1) << 8);
    }

    // ---------------------------------------------------------------- addressing

    int Imm() => PC++;

    int Zp() => Read(PC++);

    int Zpx()
    {
        int b = Read(PC++);
        Read(b);
        return (b + X) & 0xFF;
    }

    int Zpy()
    {
        int b = Read(PC++);
        Read(b);
        return (b + Y) & 0xFF;
    }

    int Abs()
    {
        int lo = Read(PC++);
        int hi = Read(PC++);
        return lo | hi << 8;
    }

    int Abx(bool alwaysDummy)
    {
        int b = Abs();
        int a = (b + X) & 0xFFFF;
        if (alwaysDummy || ((a ^ b) & 0xFF00) != 0)
            Read((b & 0xFF00) | (a & 0xFF));
        return a;
    }

    int Aby(bool alwaysDummy)
    {
        int b = Abs();
        int a = (b + Y) & 0xFFFF;
        if (alwaysDummy || ((a ^ b) & 0xFF00) != 0)
            Read((b & 0xFF00) | (a & 0xFF));
        return a;
    }

    int Izx()
    {
        int z = Read(PC++);
        Read(z);
        z = (z + X) & 0xFF;
        int lo = Read(z);
        int hi = Read((z + 1) & 0xFF);
        return lo | hi << 8;
    }

    int Izy(bool alwaysDummy)
    {
        int z = Read(PC++);
        int lo = Read(z);
        int hi = Read((z + 1) & 0xFF);
        int b = lo | hi << 8;
        int a = (b + Y) & 0xFFFF;
        if (alwaysDummy || ((a ^ b) & 0xFF00) != 0)
            Read((b & 0xFF00) | (a & 0xFF));
        return a;
    }

    // ---------------------------------------------------------------- helpers

    void SetZN(byte v) => P = (byte)((P & ~(FlagZ | FlagN)) | (v == 0 ? FlagZ : 0) | (v & 0x80));

    void SetFlag(byte flag, bool on) => P = on ? (byte)(P | flag) : (byte)(P & ~flag);

    bool Carry => (P & FlagC) != 0;

    void Implied() => Read(PC);

    void Adc(byte v)
    {
        int sum = A + v + (Carry ? 1 : 0);
        SetFlag(FlagC, sum > 0xFF);
        SetFlag(FlagV, (~(A ^ v) & (A ^ sum) & 0x80) != 0);
        A = (byte)sum;
        SetZN(A);
    }

    void Sbc(byte v) => Adc((byte)~v);

    void Compare(byte reg, byte v)
    {
        SetFlag(FlagC, reg >= v);
        SetZN((byte)(reg - v));
    }

    byte AslV(byte v) { SetFlag(FlagC, (v & 0x80) != 0); v <<= 1; SetZN(v); return v; }
    byte LsrV(byte v) { SetFlag(FlagC, (v & 0x01) != 0); v >>= 1; SetZN(v); return v; }
    byte RolV(byte v) { int c = Carry ? 1 : 0; SetFlag(FlagC, (v & 0x80) != 0); v = (byte)(v << 1 | c); SetZN(v); return v; }
    byte RorV(byte v) { int c = Carry ? 0x80 : 0; SetFlag(FlagC, (v & 0x01) != 0); v = (byte)(v >> 1 | c); SetZN(v); return v; }

    byte RmwRead(int a)
    {
        byte v = Read(a);
        Write(a, v);
        return v;
    }

    void Asl(int a) => Write(a, AslV(RmwRead(a)));
    void Lsr(int a) => Write(a, LsrV(RmwRead(a)));
    void Rol(int a) => Write(a, RolV(RmwRead(a)));
    void Ror(int a) => Write(a, RorV(RmwRead(a)));
    void Inc(int a) { byte v = (byte)(RmwRead(a) + 1); SetZN(v); Write(a, v); }
    void Dec(int a) { byte v = (byte)(RmwRead(a) - 1); SetZN(v); Write(a, v); }

    void Slo(int a) { byte v = AslV(RmwRead(a)); Write(a, v); A |= v; SetZN(A); }
    void Rla(int a) { byte v = RolV(RmwRead(a)); Write(a, v); A &= v; SetZN(A); }
    void Sre(int a) { byte v = LsrV(RmwRead(a)); Write(a, v); A ^= v; SetZN(A); }
    void Rra(int a) { byte v = RorV(RmwRead(a)); Write(a, v); Adc(v); }
    void Dcp(int a) { byte v = (byte)(RmwRead(a) - 1); Write(a, v); Compare(A, v); }
    void Isc(int a) { byte v = (byte)(RmwRead(a) + 1); Write(a, v); Sbc(v); }

    void Ora(int a) { A |= Read(a); SetZN(A); }
    void And(int a) { A &= Read(a); SetZN(A); }
    void Eor(int a) { A ^= Read(a); SetZN(A); }
    void Lda(int a) { A = Read(a); SetZN(A); }
    void Ldx(int a) { X = Read(a); SetZN(X); }
    void Ldy(int a) { Y = Read(a); SetZN(Y); }
    void Lax(int a) { A = X = Read(a); SetZN(A); }
    void Cmp(int a) => Compare(A, Read(a));
    void Cpx(int a) => Compare(X, Read(a));
    void Cpy(int a) => Compare(Y, Read(a));
    void AdcM(int a) => Adc(Read(a));
    void SbcM(int a) => Sbc(Read(a));
    void Nop(int a) => Read(a);

    void Bit(int a)
    {
        byte v = Read(a);
        SetFlag(FlagZ, (A & v) == 0);
        P = (byte)((P & 0x3F) | (v & 0xC0));
    }

    void Branch(bool cond)
    {
        sbyte off = (sbyte)Read(PC++);
        if (!cond)
            return;

        // A taken branch doesn't poll on its extra cycle: an IRQ that appears just now waits
        // one more instruction (unless a page crossing adds another cycle that polls again).
        if (_runIrq && !_prevRunIrq)
            _runIrq = false;

        Read(PC);
        int target = (PC + off) & 0xFFFF;
        if (((target ^ PC) & 0xFF00) != 0)
            Read((PC & 0xFF00) | (target & 0xFF));
        PC = (ushort)target;
    }

    // SHA/SHX/SHY/TAS: store reg & (high byte of base + 1); on page cross the high byte is corrupted.
    void UnstableStore(int baseAddr, int index, byte value)
    {
        int a = (baseAddr + index) & 0xFFFF;
        Read((baseAddr & 0xFF00) | (a & 0xFF));
        byte v = (byte)(value & ((baseAddr >> 8) + 1));
        if (((a ^ baseAddr) & 0xFF00) != 0)
            a = (v << 8) | (a & 0xFF);
        Write(a, v);
    }

    int IzyBase()
    {
        int z = Read(PC++);
        int lo = Read(z);
        int hi = Read((z + 1) & 0xFF);
        return lo | hi << 8;
    }

    void Execute(byte op)
    {
        switch (op)
        {
            // ---- ORA / AND / EOR / ADC
            case 0x01: Ora(Izx()); break;
            case 0x05: Ora(Zp()); break;
            case 0x09: Ora(Imm()); break;
            case 0x0D: Ora(Abs()); break;
            case 0x11: Ora(Izy(false)); break;
            case 0x15: Ora(Zpx()); break;
            case 0x19: Ora(Aby(false)); break;
            case 0x1D: Ora(Abx(false)); break;

            case 0x21: And(Izx()); break;
            case 0x25: And(Zp()); break;
            case 0x29: And(Imm()); break;
            case 0x2D: And(Abs()); break;
            case 0x31: And(Izy(false)); break;
            case 0x35: And(Zpx()); break;
            case 0x39: And(Aby(false)); break;
            case 0x3D: And(Abx(false)); break;

            case 0x41: Eor(Izx()); break;
            case 0x45: Eor(Zp()); break;
            case 0x49: Eor(Imm()); break;
            case 0x4D: Eor(Abs()); break;
            case 0x51: Eor(Izy(false)); break;
            case 0x55: Eor(Zpx()); break;
            case 0x59: Eor(Aby(false)); break;
            case 0x5D: Eor(Abx(false)); break;

            case 0x61: AdcM(Izx()); break;
            case 0x65: AdcM(Zp()); break;
            case 0x69: AdcM(Imm()); break;
            case 0x6D: AdcM(Abs()); break;
            case 0x71: AdcM(Izy(false)); break;
            case 0x75: AdcM(Zpx()); break;
            case 0x79: AdcM(Aby(false)); break;
            case 0x7D: AdcM(Abx(false)); break;

            // ---- STA / LDA / CMP / SBC
            case 0x81: Write(Izx(), A); break;
            case 0x85: Write(Zp(), A); break;
            case 0x8D: Write(Abs(), A); break;
            case 0x91: Write(Izy(true), A); break;
            case 0x95: Write(Zpx(), A); break;
            case 0x99: Write(Aby(true), A); break;
            case 0x9D: Write(Abx(true), A); break;

            case 0xA1: Lda(Izx()); break;
            case 0xA5: Lda(Zp()); break;
            case 0xA9: Lda(Imm()); break;
            case 0xAD: Lda(Abs()); break;
            case 0xB1: Lda(Izy(false)); break;
            case 0xB5: Lda(Zpx()); break;
            case 0xB9: Lda(Aby(false)); break;
            case 0xBD: Lda(Abx(false)); break;

            case 0xC1: Cmp(Izx()); break;
            case 0xC5: Cmp(Zp()); break;
            case 0xC9: Cmp(Imm()); break;
            case 0xCD: Cmp(Abs()); break;
            case 0xD1: Cmp(Izy(false)); break;
            case 0xD5: Cmp(Zpx()); break;
            case 0xD9: Cmp(Aby(false)); break;
            case 0xDD: Cmp(Abx(false)); break;

            case 0xE1: SbcM(Izx()); break;
            case 0xE5: SbcM(Zp()); break;
            case 0xE9: SbcM(Imm()); break;
            case 0xEB: SbcM(Imm()); break;
            case 0xED: SbcM(Abs()); break;
            case 0xF1: SbcM(Izy(false)); break;
            case 0xF5: SbcM(Zpx()); break;
            case 0xF9: SbcM(Aby(false)); break;
            case 0xFD: SbcM(Abx(false)); break;

            // ---- shifts / inc / dec
            case 0x06: Asl(Zp()); break;
            case 0x0A: Implied(); A = AslV(A); break;
            case 0x0E: Asl(Abs()); break;
            case 0x16: Asl(Zpx()); break;
            case 0x1E: Asl(Abx(true)); break;

            case 0x26: Rol(Zp()); break;
            case 0x2A: Implied(); A = RolV(A); break;
            case 0x2E: Rol(Abs()); break;
            case 0x36: Rol(Zpx()); break;
            case 0x3E: Rol(Abx(true)); break;

            case 0x46: Lsr(Zp()); break;
            case 0x4A: Implied(); A = LsrV(A); break;
            case 0x4E: Lsr(Abs()); break;
            case 0x56: Lsr(Zpx()); break;
            case 0x5E: Lsr(Abx(true)); break;

            case 0x66: Ror(Zp()); break;
            case 0x6A: Implied(); A = RorV(A); break;
            case 0x6E: Ror(Abs()); break;
            case 0x76: Ror(Zpx()); break;
            case 0x7E: Ror(Abx(true)); break;

            case 0xC6: Dec(Zp()); break;
            case 0xCE: Dec(Abs()); break;
            case 0xD6: Dec(Zpx()); break;
            case 0xDE: Dec(Abx(true)); break;

            case 0xE6: Inc(Zp()); break;
            case 0xEE: Inc(Abs()); break;
            case 0xF6: Inc(Zpx()); break;
            case 0xFE: Inc(Abx(true)); break;

            // ---- X / Y loads, stores and compares
            case 0xA2: Ldx(Imm()); break;
            case 0xA6: Ldx(Zp()); break;
            case 0xAE: Ldx(Abs()); break;
            case 0xB6: Ldx(Zpy()); break;
            case 0xBE: Ldx(Aby(false)); break;

            case 0xA0: Ldy(Imm()); break;
            case 0xA4: Ldy(Zp()); break;
            case 0xAC: Ldy(Abs()); break;
            case 0xB4: Ldy(Zpx()); break;
            case 0xBC: Ldy(Abx(false)); break;

            case 0x86: Write(Zp(), X); break;
            case 0x8E: Write(Abs(), X); break;
            case 0x96: Write(Zpy(), X); break;

            case 0x84: Write(Zp(), Y); break;
            case 0x8C: Write(Abs(), Y); break;
            case 0x94: Write(Zpx(), Y); break;

            case 0xE0: Cpx(Imm()); break;
            case 0xE4: Cpx(Zp()); break;
            case 0xEC: Cpx(Abs()); break;

            case 0xC0: Cpy(Imm()); break;
            case 0xC4: Cpy(Zp()); break;
            case 0xCC: Cpy(Abs()); break;

            case 0x24: Bit(Zp()); break;
            case 0x2C: Bit(Abs()); break;

            // ---- branches
            case 0x10: Branch((P & FlagN) == 0); break;
            case 0x30: Branch((P & FlagN) != 0); break;
            case 0x50: Branch((P & FlagV) == 0); break;
            case 0x70: Branch((P & FlagV) != 0); break;
            case 0x90: Branch((P & FlagC) == 0); break;
            case 0xB0: Branch((P & FlagC) != 0); break;
            case 0xD0: Branch((P & FlagZ) == 0); break;
            case 0xF0: Branch((P & FlagZ) != 0); break;

            // ---- jumps and subroutines
            case 0x4C:
                PC = (ushort)Abs();
                break;

            case 0x6C:
            {
                int ptr = Abs();
                int lo = Read(ptr);
                int hi = Read((ptr & 0xFF00) | ((ptr + 1) & 0xFF));
                PC = (ushort)(lo | hi << 8);
                break;
            }

            case 0x20:
            {
                int lo = Read(PC++);
                Read(0x100 | S);
                Push((byte)(PC >> 8));
                Push((byte)PC);
                int hi = Read(PC);
                PC = (ushort)(lo | hi << 8);
                break;
            }

            case 0x60:
            {
                Implied();
                Read(0x100 | S);
                int lo = Pull();
                int hi = Pull();
                PC = (ushort)(lo | hi << 8);
                Read(PC++);
                break;
            }

            case 0x40:
            {
                Implied();
                Read(0x100 | S);
                P = (byte)((Pull() & ~FlagB) | FlagU);
                int lo = Pull();
                int hi = Pull();
                PC = (ushort)(lo | hi << 8);
                break;
            }

            case 0x00:
            {
                Read(PC++);
                Push((byte)(PC >> 8));
                Push((byte)PC);
                int vector = 0xFFFE;
                if (_needNmi)
                {
                    _needNmi = false;
                    vector = 0xFFFA;
                }
                Push((byte)(P | FlagB | FlagU));
                P |= FlagI;
                PC = (ushort)(Read(vector) | Read(vector + 1) << 8);
                _prevNeedNmi = false;
                break;
            }

            // ---- stack
            case 0x08: Implied(); Push((byte)(P | FlagB | FlagU)); break;
            case 0x48: Implied(); Push(A); break;
            case 0x28: Implied(); Read(0x100 | S); P = (byte)((Pull() & ~FlagB) | FlagU); break;
            case 0x68: Implied(); Read(0x100 | S); A = Pull(); SetZN(A); break;

            // ---- flags
            case 0x18: Implied(); P &= unchecked((byte)~FlagC); break;
            case 0x38: Implied(); P |= FlagC; break;
            case 0x58: Implied(); P &= unchecked((byte)~FlagI); break;
            case 0x78: Implied(); P |= FlagI; break;
            case 0xB8: Implied(); P &= unchecked((byte)~FlagV); break;
            case 0xD8: Implied(); P &= unchecked((byte)~FlagD); break;
            case 0xF8: Implied(); P |= FlagD; break;

            // ---- register transfers
            case 0xAA: Implied(); X = A; SetZN(X); break;
            case 0xA8: Implied(); Y = A; SetZN(Y); break;
            case 0x8A: Implied(); A = X; SetZN(A); break;
            case 0x98: Implied(); A = Y; SetZN(A); break;
            case 0xBA: Implied(); X = S; SetZN(X); break;
            case 0x9A: Implied(); S = X; break;
            case 0xE8: Implied(); X++; SetZN(X); break;
            case 0xC8: Implied(); Y++; SetZN(Y); break;
            case 0xCA: Implied(); X--; SetZN(X); break;
            case 0x88: Implied(); Y--; SetZN(Y); break;

            // ---- NOPs (official and unofficial)
            case 0xEA:
            case 0x1A: case 0x3A: case 0x5A: case 0x7A: case 0xDA: case 0xFA:
                Implied();
                break;
            case 0x80: case 0x82: case 0x89: case 0xC2: case 0xE2: Nop(Imm()); break;
            case 0x04: case 0x44: case 0x64: Nop(Zp()); break;
            case 0x14: case 0x34: case 0x54: case 0x74: case 0xD4: case 0xF4: Nop(Zpx()); break;
            case 0x0C: Nop(Abs()); break;
            case 0x1C: case 0x3C: case 0x5C: case 0x7C: case 0xDC: case 0xFC: Nop(Abx(false)); break;

            // ---- unofficial: SLO RLA SRE RRA DCP ISC
            case 0x03: Slo(Izx()); break;
            case 0x07: Slo(Zp()); break;
            case 0x0F: Slo(Abs()); break;
            case 0x13: Slo(Izy(true)); break;
            case 0x17: Slo(Zpx()); break;
            case 0x1B: Slo(Aby(true)); break;
            case 0x1F: Slo(Abx(true)); break;

            case 0x23: Rla(Izx()); break;
            case 0x27: Rla(Zp()); break;
            case 0x2F: Rla(Abs()); break;
            case 0x33: Rla(Izy(true)); break;
            case 0x37: Rla(Zpx()); break;
            case 0x3B: Rla(Aby(true)); break;
            case 0x3F: Rla(Abx(true)); break;

            case 0x43: Sre(Izx()); break;
            case 0x47: Sre(Zp()); break;
            case 0x4F: Sre(Abs()); break;
            case 0x53: Sre(Izy(true)); break;
            case 0x57: Sre(Zpx()); break;
            case 0x5B: Sre(Aby(true)); break;
            case 0x5F: Sre(Abx(true)); break;

            case 0x63: Rra(Izx()); break;
            case 0x67: Rra(Zp()); break;
            case 0x6F: Rra(Abs()); break;
            case 0x73: Rra(Izy(true)); break;
            case 0x77: Rra(Zpx()); break;
            case 0x7B: Rra(Aby(true)); break;
            case 0x7F: Rra(Abx(true)); break;

            case 0xC3: Dcp(Izx()); break;
            case 0xC7: Dcp(Zp()); break;
            case 0xCF: Dcp(Abs()); break;
            case 0xD3: Dcp(Izy(true)); break;
            case 0xD7: Dcp(Zpx()); break;
            case 0xDB: Dcp(Aby(true)); break;
            case 0xDF: Dcp(Abx(true)); break;

            case 0xE3: Isc(Izx()); break;
            case 0xE7: Isc(Zp()); break;
            case 0xEF: Isc(Abs()); break;
            case 0xF3: Isc(Izy(true)); break;
            case 0xF7: Isc(Zpx()); break;
            case 0xFB: Isc(Aby(true)); break;
            case 0xFF: Isc(Abx(true)); break;

            // ---- unofficial: LAX SAX
            case 0xA3: Lax(Izx()); break;
            case 0xA7: Lax(Zp()); break;
            case 0xAF: Lax(Abs()); break;
            case 0xB3: Lax(Izy(false)); break;
            case 0xB7: Lax(Zpy()); break;
            case 0xBF: Lax(Aby(false)); break;
            case 0xAB: A = X = Read(Imm()); SetZN(A); break;

            case 0x83: Write(Izx(), (byte)(A & X)); break;
            case 0x87: Write(Zp(), (byte)(A & X)); break;
            case 0x8F: Write(Abs(), (byte)(A & X)); break;
            case 0x97: Write(Zpy(), (byte)(A & X)); break;

            // ---- unofficial: immediate oddities
            case 0x0B:
            case 0x2B:
                A &= Read(Imm());
                SetZN(A);
                SetFlag(FlagC, (A & 0x80) != 0);
                break;

            case 0x4B:
                A &= Read(Imm());
                A = LsrV(A);
                break;

            case 0x6B:
                A &= Read(Imm());
                A = (byte)(A >> 1 | (Carry ? 0x80 : 0));
                SetZN(A);
                SetFlag(FlagC, (A & 0x40) != 0);
                SetFlag(FlagV, (((A >> 6) ^ (A >> 5)) & 1) != 0);
                break;

            case 0xCB:
            {
                byte v = Read(Imm());
                int ax = A & X;
                SetFlag(FlagC, ax >= v);
                X = (byte)(ax - v);
                SetZN(X);
                break;
            }

            case 0x8B:
                A = (byte)((A | 0xEE) & X & Read(Imm()));
                SetZN(A);
                break;

            case 0xBB:
            {
                byte v = (byte)(Read(Aby(false)) & S);
                A = X = S = v;
                SetZN(v);
                break;
            }

            // ---- unofficial: unstable stores
            case 0x9C: UnstableStore(Abs(), X, Y); break;
            case 0x9E: UnstableStore(Abs(), Y, X); break;
            case 0x9F: UnstableStore(Abs(), Y, (byte)(A & X)); break;
            case 0x93: UnstableStore(IzyBase(), Y, (byte)(A & X)); break;
            case 0x9B:
                S = (byte)(A & X);
                UnstableStore(Abs(), Y, S);
                break;

            // ---- KIL / JAM
            default:
                Jammed = true;
                break;
        }
    }
}
