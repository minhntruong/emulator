namespace Nmos6502;

[Flags]
public enum StatusFlags : byte
{
    Carry = 0x01,
    Zero = 0x02,
    InterruptDisable = 0x04,
    Decimal = 0x08,
    Break = 0x10,  // not a real flip-flop: only exists in the copy of P pushed on the stack
    Unused = 0x20, // always reads as 1
    Overflow = 0x40,
    Negative = 0x80,
}

/// <summary>
/// An NMOS 6502 / 6510 that follows "64doc" (the NMOS 65xx instruction set
/// documentation by John West and Marko Mäkelä), down to the cycle:
/// <list type="bullet">
/// <item>Every cycle is exactly one bus access, including the dummy reads and writes
/// listed in the document's per-addressing-mode tables. Read-modify-write
/// instructions write the unmodified value first.</item>
/// <item>All 256 opcodes, including the undocumented ones, the unstable ANE/LXA
/// (with a configurable magic constant) and SHA/SHX/SHY/SHS with the page-crossing quirk.</item>
/// <item>NMOS decimal mode with its undocumented N, V and Z behaviour.</item>
/// <item>The JMP ($xxFF) page-wrap bug and zero page index wrap-around.</item>
/// <item>IRQ (level) and NMI (edge), polled before the last cycle of each instruction,
/// so CLI/SEI/PLP take effect one instruction late. The vector is chosen late in the
/// sequence, so an NMI can hijack BRK or IRQ.</item>
/// </list>
/// </summary>
public sealed class Cpu
{
    private readonly IBus _bus;

    public Cpu(IBus bus) => _bus = bus;

    // The following 3 vectors are fixed by the physical 6502 die itself
    public const ushort NmiVector = 0xFFFA;    // the NMI vector is edge-triggered, so it is taken only when the line goes from high to low
    public const ushort ResetVector = 0xFFFC;  // the reset vector is read during the reset sequence, so it is taken only when the line goes from low to high
    public const ushort IrqVector = 0xFFFE;    // the IRQ vector is level-triggered, so it is taken whenever the line is low

    // ---- Registers ----------------------------------------------------------

    public byte A { get; set; }     // Accumulator
    public byte X { get; set; }     // X index registers
    public byte Y { get; set; }     // Y index registers
    public byte S { get; set; }     // Stack pointer
    public ushort PC { get; set; }  // Program counter

    public bool C { get; set; }  // Carry
    public bool Z { get; set; }  // Zero
    public bool I { get; set; }  // Interrupt disable
    public bool D { get; set; }  // Decimal mode
    public bool V { get; set; }  // Overflow
    public bool N { get; set; }  // Negative

    /// <summary>The status register. Reading always gives B and the unused bit as 1,
    /// like PHP does. Writing ignores both.</summary>
    public byte P
    {
        get => (byte)
            (
                (C ? 0x01 : 0) | 
                (Z ? 0x02 : 0) | 
                (I ? 0x04 : 0) | 
                (D ? 0x08 : 0) | 
                0x30           | 
                (V ? 0x40 : 0) | 
                (N ? 0x80 : 0)
            );
        set
        {
            C = (value & 0x01) != 0; 
            Z = (value & 0x02) != 0; 
            I = (value & 0x04) != 0;
            D = (value & 0x08) != 0; 
            V = (value & 0x40) != 0;
            N = (value & 0x80) != 0;
        }
    }

    // ---- State visible to the outside --------------------------------------

    /// <summary>Total number of clock cycles (= bus accesses) so far.</summary>
    public long Cycles { get; private set; }

    /// <summary>True after a JAM opcode. Only <see cref="Reset"/> gets the processor going again.</summary>
    public bool Jammed { get; private set; }

    /// <summary>The address of the opcode currently executing (or last executed).</summary>
    public ushort InstructionAddress { get; private set; }

    /// <summary>The magic constant that ANE ($8B) ORs into A. 64doc: usually $EE,
    /// sometimes $FE, and it varies between chips and with temperature.</summary>
    public byte AneMagic { get; set; } = 0xEE;

    /// <summary>The magic constant that LXA ($AB) ORs into A.</summary>
    public byte LxaMagic { get; set; } = 0xEE;

    // ---- Interrupt lines ----------------------------------------------------

    private bool _nmiLine;
    private bool _nmiPending;   // the edge detector's latch
    private bool _pollIrq;      // result of the most recent poll
    private bool _pollNmi;
    private bool _skipPoll;     // the next cycle must not update the poll
    private bool _interruptDue; // service an interrupt instead of fetching the next opcode

    /// <summary>The IRQ line (true = asserted). Level triggered: it is taken whenever
    /// it is asserted at the poll and I is clear.</summary>
    public bool IrqLine { get; set; }

    /// <summary>The NMI line (true = asserted). Edge triggered: only going from
    /// unasserted to asserted requests an interrupt.</summary>
    public bool NmiLine
    {
        get => _nmiLine;
        set
        {
            if (value && !_nmiLine) _nmiPending = true;
            _nmiLine = value;
        }
    }

    /// <summary>Pulses the NMI line: one falling edge.</summary>
    public void TriggerNmi() => _nmiPending = true;

    // ---- Bus access: one call = one cycle ----------------------------------

    private void Poll()
    {
        // The poll at the start of a cycle sees the lines as the previous cycle left them.
        // The poll that counts is the one made at the start of the instruction's last
        // cycle, i.e. the state at the end of its second-to-last cycle.
        if (_skipPoll) { _skipPoll = false; return; }
        _pollNmi = _nmiPending;
        _pollIrq = IrqLine && !I;
    }

    private byte Read(ushort address)
    {
        Poll();
        Cycles++;
        return _bus.Read(address);
    }

    private void Write(ushort address, byte value)
    {
        Poll();
        Cycles++;
        _bus.Write(address, value);
    }

    private byte FetchFromPC() => Read(PC++);

    // Push a value onto the stack ($0100 + S) and decrement S
    private void Push(byte value) => Write((ushort)(0x0100 | S--), value);

    // Increment S and pull a value from the stack ($0100 + S)
    private byte Pull() => Read((ushort)(0x0100 | ++S));

    // ---- Reset and stepping -------------------------------------------------

    /// <summary>
    /// The RESET sequence: 7 cycles. The three stack "pushes" are reads, so S drops
    /// by three and nothing is written. Then PC is loaded from $FFFC/$FFFD. I is set.
    /// The other registers, D included, keep their values (64doc: the reset routine
    /// must set D itself).
    /// </summary>
    public void Reset()
    {
        Jammed = false;
        _nmiPending = _pollNmi = _pollIrq = _interruptDue = _skipPoll = false;
        Read(PC);
        Read(PC);
        Read((ushort)(0x0100 | S--));
        Read((ushort)(0x0100 | S--));
        Read((ushort)(0x0100 | S--));
        I = true;
        byte lo = Read(ResetVector);
        byte hi = Read(ResetVector + 1);
        PC = (ushort)(lo | hi << 8);
    }

    /// <summary>Runs one instruction, or one interrupt sequence. Returns the number of cycles used.</summary>
    public int Step()
    {
        long start = Cycles;

        if (Jammed)
        {
            // The bus keeps going but nothing happens: the address bus sits at $FFFF.
            Read(0xFFFF);
            return 1;
        }

        if (_interruptDue)
        {
            _interruptDue = false;
            InterruptSequence();
            return (int)(Cycles - start);
        }

        InstructionAddress = PC;
        byte opcode = FetchFromPC();
        Execute(opcode);

        _interruptDue = !Jammed && (_pollNmi || _pollIrq);
        return (int)(Cycles - start);
    }

    /// <summary>Runs instructions until at least <paramref name="cycles"/> cycles have passed.</summary>
    public void Run(long cycles)
    {
        long end = Cycles + cycles;
        while (Cycles < end) Step();
    }

    // ---- Interrupts ---------------------------------------------------------

    /// <summary>
    /// IRQ/NMI: 7 cycles. The opcode fetch happens but is thrown away and PC is not
    /// incremented. B is clear in the pushed P. The vector is chosen when it is
    /// fetched, so an NMI arriving during an IRQ sequence takes it over.
    /// </summary>
    private void InterruptSequence()
    {
        Read(PC);  // opcode fetch, discarded
        Read(PC);  // operand fetch, discarded
        Push((byte)(PC >> 8));
        Push((byte)PC);

        // Push the processor status with Break clear
        Push((byte)(P & ~(byte)StatusFlags.Break));
        LoadVector(_nmiPending ? NmiVector : IrqVector);
    }

    private void LoadVector(ushort vector)
    {
        if (vector == NmiVector) _nmiPending = false;
        I = true;
        byte lo = Read(vector);
        byte hi = Read((ushort)(vector + 1));
        PC = (ushort)(lo | hi << 8);
        // No interrupt is taken before the first instruction of the handler has run.
        _pollIrq = _pollNmi = false;
    }

    // ---- Execution ------------------------------------------------------------

    private void Execute(byte opcode)
    {
        var op = Opcodes.Table[opcode];
        switch (op.Mnemonic)
        {
            // -- Read instructions --
            case Mnemonic.LDA or Mnemonic.LDX or Mnemonic.LDY or Mnemonic.ADC or Mnemonic.SBC
                or Mnemonic.AND or Mnemonic.ORA or Mnemonic.EOR or Mnemonic.CMP or Mnemonic.CPX
                or Mnemonic.CPY or Mnemonic.BIT or Mnemonic.LAX or Mnemonic.LAS or Mnemonic.ANC
                or Mnemonic.ASR or Mnemonic.ARR or Mnemonic.ANE or Mnemonic.LXA or Mnemonic.SBX:
                ReadOperation(op.Mnemonic, ReadOperand(op.Mode));
                return;

            case Mnemonic.NOP:
                if (op.Mode == AddressingMode.Implied) Read(PC);
                else ReadOperand(op.Mode); // undocumented NOPs read their operand, like LDA would
                return;

            // -- Read-modify-write instructions --
            case Mnemonic.ASL or Mnemonic.LSR or Mnemonic.ROL or Mnemonic.ROR
                when op.Mode == AddressingMode.Accumulator:
                Read(PC);
                A = Modify(op.Mnemonic, A);
                return;

            case Mnemonic.ASL or Mnemonic.LSR or Mnemonic.ROL or Mnemonic.ROR or Mnemonic.INC
                or Mnemonic.DEC or Mnemonic.SLO or Mnemonic.RLA or Mnemonic.SRE or Mnemonic.RRA
                or Mnemonic.DCP or Mnemonic.ISB:
            {
                ushort address = EffectiveAddress(op.Mode, Access.ReadModifyWrite);
                byte value = Read(address);
                Write(address, value); // NMOS: the unmodified value is written back first
                Write(address, Modify(op.Mnemonic, value));
                return;
            }

            // -- Write instructions --
            case Mnemonic.STA: Write(EffectiveAddress(op.Mode, Access.Write), A); return;
            case Mnemonic.STX: Write(EffectiveAddress(op.Mode, Access.Write), X); return;
            case Mnemonic.STY: Write(EffectiveAddress(op.Mode, Access.Write), Y); return;
            case Mnemonic.SAX: Write(EffectiveAddress(op.Mode, Access.Write), (byte)(A & X)); return;

            case Mnemonic.SHA: StoreAndHigh(op.Mode, (byte)(A & X)); return;
            case Mnemonic.SHX: StoreAndHigh(op.Mode, X); return;
            case Mnemonic.SHY: StoreAndHigh(op.Mode, Y); return;
            case Mnemonic.SHS: S = (byte)(A & X); StoreAndHigh(op.Mode, S); return;

            // -- Branches --
            case Mnemonic.BPL: Branch(!N); return;
            case Mnemonic.BMI: Branch(N); return;
            case Mnemonic.BVC: Branch(!V); return;
            case Mnemonic.BVS: Branch(V); return;
            case Mnemonic.BCC: Branch(!C); return;
            case Mnemonic.BCS: Branch(C); return;
            case Mnemonic.BNE: Branch(!Z); return;
            case Mnemonic.BEQ: Branch(Z); return;

            // -- Implied: 2 cycles, the second reads the next opcode and throws it away --
            case Mnemonic.CLC: Read(PC); C = false; return;
            case Mnemonic.SEC: Read(PC); C = true; return;
            case Mnemonic.CLI: Read(PC); I = false; return;
            case Mnemonic.SEI: Read(PC); I = true; return;
            case Mnemonic.CLV: Read(PC); V = false; return;
            case Mnemonic.CLD: Read(PC); D = false; return;
            case Mnemonic.SED: Read(PC); D = true; return;
            case Mnemonic.TAX: Read(PC); X = SetNZ(A); return;
            case Mnemonic.TAY: Read(PC); Y = SetNZ(A); return;
            case Mnemonic.TXA: Read(PC); A = SetNZ(X); return;
            case Mnemonic.TYA: Read(PC); A = SetNZ(Y); return;
            case Mnemonic.TSX: Read(PC); X = SetNZ(S); return;
            case Mnemonic.TXS: Read(PC); S = X; return;
            case Mnemonic.INX: Read(PC); X = SetNZ((byte)(X + 1)); return;
            case Mnemonic.INY: Read(PC); Y = SetNZ((byte)(Y + 1)); return;
            case Mnemonic.DEX: Read(PC); X = SetNZ((byte)(X - 1)); return;
            case Mnemonic.DEY: Read(PC); Y = SetNZ((byte)(Y - 1)); return;

            // -- Stack --
            case Mnemonic.PHA: Read(PC); Push(A); return;
            case Mnemonic.PHP: Read(PC); Push(P); return; // B is pushed as 1
            case Mnemonic.PLA:
                Read(PC);
                Read((ushort)(0x0100 | S)); // increment S
                A = SetNZ(Pull());
                return;
            case Mnemonic.PLP:
                Read(PC);
                Read((ushort)(0x0100 | S));
                P = Pull();
                return;

            // -- Jumps and subroutines --
            case Mnemonic.JMP when op.Mode == AddressingMode.Absolute:
            {
                byte lo = FetchFromPC();
                byte hi = Read(PC);
                PC = (ushort)(lo | hi << 8);
                return;
            }
            case Mnemonic.JMP:
            {
                byte lo = FetchFromPC();
                byte hi = FetchFromPC();
                // The page-wrap bug: the high byte comes from the start of the same page.
                byte targetLo = Read((ushort)(hi << 8 | lo));
                byte targetHi = Read((ushort)(hi << 8 | (byte)(lo + 1)));
                PC = (ushort)(targetLo | targetHi << 8);
                return;
            }
            case Mnemonic.JSR:
            {
                byte lo = FetchFromPC();
                Read((ushort)(0x0100 | S)); // internal operation; the address bus shows the stack
                Push((byte)(PC >> 8));
                Push((byte)PC);
                byte hi = Read(PC);
                PC = (ushort)(lo | hi << 8);
                return;
            }
            case Mnemonic.RTS:
            {
                Read(PC);
                Read((ushort)(0x0100 | S));
                byte lo = Pull();
                byte hi = Pull();
                PC = (ushort)(lo | hi << 8);
                Read(PC++); // increment PC
                return;
            }
            case Mnemonic.RTI:
            {
                Read(PC);
                Read((ushort)(0x0100 | S));
                P = Pull();
                byte lo = Pull();
                byte hi = Pull();
                PC = (ushort)(lo | hi << 8);
                return;
            }
            case Mnemonic.BRK:
            {
                FetchFromPC(); // the padding byte: BRK returns to the address after it
                Push((byte)(PC >> 8));
                Push((byte)PC);
                Push(P); // B set
                // An NMI that arrives before the vector fetch takes over the BRK
                // (64doc: the NMI vector is used and B is still set in the pushed P).
                LoadVector(_nmiPending ? NmiVector : IrqVector);
                return;
            }

            case Mnemonic.JAM:
                Read(PC);
                Jammed = true;
                return;
        }
        throw new InvalidOperationException($"Unhandled opcode {opcode:X2}");
    }

    // ---- Addressing modes ---------------------------------------------------

    private enum Access { Read, ReadModifyWrite, Write }

    /// <summary>Reads the operand of a read instruction, using the mode's cycles.</summary>
    private byte ReadOperand(AddressingMode mode) =>
        mode == AddressingMode.Immediate ? FetchFromPC() : Read(EffectiveAddress(mode, Access.Read));

    /// <summary>
    /// Runs the addressing cycles of <paramref name="mode"/> and returns the effective
    /// address. The caller makes the final access(es). Indexed modes that cross a page
    /// first read from the address with the high byte not yet fixed up. Reads skip that
    /// cycle when no page is crossed. Writes and read-modify-writes always make it.
    /// </summary>
    private ushort EffectiveAddress(AddressingMode mode, Access access)
    {
        switch (mode)
        {
            case AddressingMode.ZeroPage:
                return FetchFromPC();

            case AddressingMode.ZeroPageX:
            case AddressingMode.ZeroPageY:
            {
                byte zp = FetchFromPC();
                Read(zp); // dummy read while the index is added
                return (byte)(zp + (mode == AddressingMode.ZeroPageX ? X : Y)); // wraps in page zero
            }

            case AddressingMode.Absolute:
            {
                byte lo = FetchFromPC();
                byte hi = FetchFromPC();
                return (ushort)(lo | hi << 8);
            }

            case AddressingMode.AbsoluteX:
            case AddressingMode.AbsoluteY:
            {
                byte lo = FetchFromPC();
                byte hi = FetchFromPC();
                return Indexed(lo, hi, mode == AddressingMode.AbsoluteX ? X : Y, access);
            }

            case AddressingMode.IndirectX:
            {
                byte zp = FetchFromPC();
                Read(zp);
                zp += X;
                byte lo = Read(zp);
                byte hi = Read((byte)(zp + 1));
                return (ushort)(lo | hi << 8);
            }

            case AddressingMode.IndirectY:
            {
                byte zp = FetchFromPC();
                byte lo = Read(zp);
                byte hi = Read((byte)(zp + 1));
                return Indexed(lo, hi, Y, access);
            }
        }
        throw new InvalidOperationException($"No effective address for {mode}");
    }

    private ushort Indexed(byte lo, byte hi, byte index, Access access)
    {
        ushort target = (ushort)((lo | hi << 8) + index);
        ushort unfixed = (ushort)(hi << 8 | (byte)(lo + index));
        if (access != Access.Read || unfixed != target)
            Read(unfixed);
        return target;
    }

    /// <summary>
    /// SHA, SHX, SHY and SHS store <c>value AND (H+1)</c>, where H is the high byte of
    /// the base address before indexing. When indexing crosses a page, the stored
    /// value also becomes the high byte of the address it is stored at.
    /// </summary>
    private void StoreAndHigh(AddressingMode mode, byte value)
    {
        byte lo, hi;
        if (mode == AddressingMode.IndirectY)
        {
            byte zp = FetchFromPC();
            lo = Read(zp);
            hi = Read((byte)(zp + 1));
        }
        else
        {
            lo = FetchFromPC();
            hi = FetchFromPC();
        }
        byte index = mode == AddressingMode.AbsoluteX ? X : Y;

        Read((ushort)(hi << 8 | (byte)(lo + index)));
        byte data = (byte)(value & (hi + 1));
        ushort target = (ushort)((lo | hi << 8) + index);
        if ((target >> 8) != hi)
            target = (ushort)(data << 8 | (target & 0xFF));
        Write(target, data);
    }

    /// <summary>
    /// Branches: 2 cycles when not taken, 3 when taken, 4 when taken into another page.
    /// A taken branch that stays on its page does not poll interrupts on its last cycle,
    /// so an interrupt that arrives then waits one more instruction.
    /// </summary>
    private void Branch(bool taken)
    {
        sbyte offset = (sbyte)FetchFromPC();
        if (!taken) return;

        ushort target = (ushort)(PC + offset);
        ushort unfixed = (ushort)(PC & 0xFF00 | (byte)target);
        bool crossesPage = unfixed != target;

        if (!crossesPage) _skipPoll = true;
        Read(PC); // read the next opcode and throw it away; add the offset to PCL
        if (!crossesPage)
        {
            PC = target;
            return;
        }
        Read(unfixed); // PCH is wrong; read and throw away while it is fixed up
        PC = target;
    }

    // ---- ALU ----------------------------------------------------------------

    private byte SetNZ(byte value)
    {
        Z = value == 0;
        N = (value & 0x80) != 0;
        return value;
    }

    private void Compare(byte register, byte value)
    {
        C = register >= value;
        SetNZ((byte)(register - value));
    }

    private void ReadOperation(Mnemonic mnemonic, byte value)
    {
        switch (mnemonic)
        {
            case Mnemonic.LDA: A = SetNZ(value); break;
            case Mnemonic.LDX: X = SetNZ(value); break;
            case Mnemonic.LDY: Y = SetNZ(value); break;
            case Mnemonic.LAX: A = X = SetNZ(value); break;
            case Mnemonic.AND: A = SetNZ((byte)(A & value)); break;
            case Mnemonic.ORA: A = SetNZ((byte)(A | value)); break;
            case Mnemonic.EOR: A = SetNZ((byte)(A ^ value)); break;
            case Mnemonic.ADC: Adc(value); break;
            case Mnemonic.SBC: Sbc(value); break;
            case Mnemonic.CMP: Compare(A, value); break;
            case Mnemonic.CPX: Compare(X, value); break;
            case Mnemonic.CPY: Compare(Y, value); break;
            case Mnemonic.BIT:
                Z = (A & value) == 0;
                N = (value & 0x80) != 0;
                V = (value & 0x40) != 0;
                break;
            case Mnemonic.LAS:
                A = X = S = SetNZ((byte)(value & S));
                break;
            case Mnemonic.ANC:
                A = SetNZ((byte)(A & value));
                C = N;
                break;
            case Mnemonic.ASR:
                A &= value;
                C = (A & 1) != 0;
                A = SetNZ((byte)(A >> 1));
                break;
            case Mnemonic.ARR: Arr(value); break;
            case Mnemonic.ANE:
                A = SetNZ((byte)((A | AneMagic) & X & value));
                break;
            case Mnemonic.LXA:
                A = X = SetNZ((byte)((A | LxaMagic) & value));
                break;
            case Mnemonic.SBX:
            {
                // X = (A AND X) - imm, without borrow. Flags like CMP: D and V are ignored.
                byte ax = (byte)(A & X);
                C = ax >= value;
                X = SetNZ((byte)(ax - value));
                break;
            }
            default:
                throw new InvalidOperationException(mnemonic.ToString());
        }
    }

    private byte Modify(Mnemonic mnemonic, byte value)
    {
        switch (mnemonic)
        {
            case Mnemonic.ASL: return SetNZ(Asl(value));
            case Mnemonic.LSR: return SetNZ(Lsr(value));
            case Mnemonic.ROL: return SetNZ(Rol(value));
            case Mnemonic.ROR: return SetNZ(Ror(value));
            case Mnemonic.INC: return SetNZ((byte)(value + 1));
            case Mnemonic.DEC: return SetNZ((byte)(value - 1));
            case Mnemonic.SLO: { byte r = Asl(value); A = SetNZ((byte)(A | r)); return r; }
            case Mnemonic.RLA: { byte r = Rol(value); A = SetNZ((byte)(A & r)); return r; }
            case Mnemonic.SRE: { byte r = Lsr(value); A = SetNZ((byte)(A ^ r)); return r; }
            case Mnemonic.RRA: { byte r = Ror(value); Adc(r); return r; }
            case Mnemonic.DCP: { byte r = (byte)(value - 1); Compare(A, r); return r; }
            case Mnemonic.ISB: { byte r = (byte)(value + 1); Sbc(r); return r; }
        }
        throw new InvalidOperationException(mnemonic.ToString());
    }

    private byte Asl(byte v) { C = (v & 0x80) != 0; return (byte)(v << 1); }
    private byte Lsr(byte v) { C = (v & 0x01) != 0; return (byte)(v >> 1); }
    private byte Rol(byte v) { bool c = C; C = (v & 0x80) != 0; return (byte)(v << 1 | (c ? 1 : 0)); }
    private byte Ror(byte v) { bool c = C; C = (v & 0x01) != 0; return (byte)(v >> 1 | (c ? 0x80 : 0)); }

    /// <summary>ADC, binary and NMOS decimal (the algorithm from 64doc).</summary>
    private void Adc(byte s)
    {
        int carry = C ? 1 : 0;
        if (!D)
        {
            int sum = A + s + carry;
            V = (~(A ^ s) & (A ^ sum) & 0x80) != 0;
            C = sum > 0xFF;
            A = SetNZ((byte)sum);
            return;
        }

        // Z comes from the binary sum. N and V come from the sum after the low
        // nybble has been adjusted but before the high one is. C comes at the end.
        int tmp = (A & 0x0F) + (s & 0x0F) + carry;
        if (tmp > 9) tmp += 6;
        tmp = tmp <= 0x0F
            ? (tmp & 0x0F) + (A & 0xF0) + (s & 0xF0)
            : (tmp & 0x0F) + (A & 0xF0) + (s & 0xF0) + 0x10;

        Z = ((A + s + carry) & 0xFF) == 0;
        N = (tmp & 0x80) != 0;
        V = ((A ^ tmp) & 0x80) != 0 && ((A ^ s) & 0x80) == 0;

        if ((tmp & 0x1F0) > 0x90) tmp += 0x60;
        C = (tmp & 0xFF0) > 0xF0;
        A = (byte)tmp;
    }

    /// <summary>SBC. In decimal mode the flags are still those of the binary
    /// subtraction (64doc: "just like CMP, its flags are not affected by the D flag").</summary>
    private void Sbc(byte s)
    {
        int borrow = C ? 0 : 1;
        int diff = A - s - borrow;
        V = ((A ^ s) & (A ^ diff) & 0x80) != 0;
        C = diff >= 0;
        SetNZ((byte)diff);

        if (!D)
        {
            A = (byte)diff;
            return;
        }

        int lo = (A & 0x0F) - (s & 0x0F) - borrow;
        int result = (lo & 0x10) != 0
            ? ((lo - 6) & 0x0F) | ((A & 0xF0) - (s & 0xF0) - 0x10)
            : (lo & 0x0F) | ((A & 0xF0) - (s & 0xF0));
        if ((result & 0x100) != 0) result -= 0x60;
        A = (byte)result;
    }

    /// <summary>ARR: AND, then ROR A, with the flags 64doc describes.</summary>
    private void Arr(byte value)
    {
        byte t = (byte)(A & value);
        byte r = (byte)(t >> 1 | (C ? 0x80 : 0));

        if (!D)
        {
            A = SetNZ(r);
            C = (r & 0x40) != 0;
            V = (((r >> 6) ^ (r >> 5)) & 1) != 0;
            return;
        }

        // Decimal: N is the old C, Z is from the rotated value, V is set when bit 6
        // changed between the AND and the ROR. Then each nybble is fixed up.
        N = C;
        Z = r == 0;
        V = ((t ^ r) & 0x40) != 0;
        int al = t & 0x0F, ah = t >> 4;
        if (al + (al & 1) > 5) r = (byte)(r & 0xF0 | (r + 6) & 0x0F);
        C = ah + (ah & 1) > 5;
        if (C) r = (byte)(r + 0x60);
        A = r;
    }
}
