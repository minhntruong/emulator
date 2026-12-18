namespace Arlet.Cpu6502;

/// <summary>The microcode states of cpu.v. Every addressing mode has its own path through them.</summary>
public enum State : byte
{
    ABS0 = 0,   // ABS     - fetch LSB
    ABS1 = 1,   // ABS     - fetch MSB
    ABSX0 = 2,  // ABS, X  - fetch LSB and send to ALU (+X)
    ABSX1 = 3,  // ABS, X  - fetch MSB and send to ALU (+Carry)
    ABSX2 = 4,  // ABS, X  - Wait for ALU (only if needed)
    BRA0 = 5,   // Branch  - fetch offset and send to ALU (+PC[7:0])
    BRA1 = 6,   // Branch  - fetch opcode, and send PC[15:8] to ALU
    BRA2 = 7,   // Branch  - fetch opcode (if page boundary crossed)
    BRK0 = 8,   // BRK/IRQ - push PCH, send S to ALU (-1)
    BRK1 = 9,   // BRK/IRQ - push PCL, send S to ALU (-1)
    BRK2 = 10,  // BRK/IRQ - push P, send S to ALU (-1)
    BRK3 = 11,  // BRK/IRQ - write S, and fetch @ fffe
    DECODE = 12, // IR is valid, decode instruction, and write prev reg
    FETCH = 13, // fetch next opcode, and perform prev ALU op
    INDX0 = 14, // (ZP,X)  - fetch ZP address, and send to ALU (+X)
    INDX1 = 15, // (ZP,X)  - fetch LSB at ZP+X, calculate ZP+X+1
    INDX2 = 16, // (ZP,X)  - fetch MSB at ZP+X+1
    INDX3 = 17, // (ZP,X)  - fetch data
    INDY0 = 18, // (ZP),Y  - fetch ZP address, and send ZP to ALU (+1)
    INDY1 = 19, // (ZP),Y  - fetch at ZP+1, and send LSB to ALU (+Y)
    INDY2 = 20, // (ZP),Y  - fetch data, and send MSB to ALU (+Carry)
    INDY3 = 21, // (ZP),Y) - fetch data (if page boundary crossed)
    JMP0 = 22,  // JMP     - fetch PCL and hold
    JMP1 = 23,  // JMP     - fetch PCH
    JMPI0 = 24, // JMP IND - fetch LSB and send to ALU for delay (+0)
    JMPI1 = 25, // JMP IND - fetch MSB, proceed with JMP0 state
    JSR0 = 26,  // JSR     - push PCH, save LSB, send S to ALU (-1)
    JSR1 = 27,  // JSR     - push PCL, send S to ALU (-1)
    JSR2 = 28,  // JSR     - write S
    JSR3 = 29,  // JSR     - fetch MSB
    PULL0 = 30, // PLP/PLA - save next op in IRHOLD, send S to ALU (+1)
    PULL1 = 31, // PLP/PLA - fetch data from stack, write S
    PULL2 = 32, // PLP/PLA - prefetch op, but don't increment PC
    PUSH0 = 33, // PHP/PHA - write A/P
    PUSH1 = 34, // PHP/PHA - fetch next op, send S to ALU (-1)
    READ = 35,  // Read memory for read/modify/write (INC, DEC, shift)
    REG = 36,   // Read register for reg-reg transfers
    RTI0 = 37,  // RTI     - send S to ALU (+1)
    RTI1 = 38,  // RTI     - read P from stack
    RTI2 = 39,  // RTI     - read PCL from stack
    RTI3 = 40,  // RTI     - read PCH from stack
    RTI4 = 41,  // RTI     - read PCH from stack
    RTS0 = 42,  // RTS     - send S to ALU (+1)
    RTS1 = 43,  // RTS     - read PCL from stack
    RTS2 = 44,  // RTS     - write PCL to ALU, read PCH
    RTS3 = 45,  // RTS     - load PC and increment
    WRITE = 46, // Write memory for read/modify/write
    ZP0 = 47,   // Z-page  - fetch ZP address
    ZPX0 = 48,  // ZP, X   - fetch ZP, and send to ALU (+X)
    ZPX1 = 49,  // ZP, X   - load from memory

    // Not in cpu.v: the two dummy cycles an NMOS 6502 runs before the stack cycles of a reset.
    RST0 = 50,  // RESET   - dummy read at PC (every clock with reset held runs this state)
    RST1 = 51,  // RESET   - dummy read at PC, then BRK0
}

/// <summary>
/// cpu.v: Arlet Ottens' Verilog model of the 6502, translated one tick at a time.
///
/// One call to <see cref="Tick"/> is one rising edge of the clock, and one clock is one
/// CPU cycle: there is no separate "step". The core expects a synchronous memory:
/// the byte for the address of one cycle is on DI in the next cycle.
///
/// How the Verilog is mapped:
///  - The "always @*" blocks (address, data out, ALU inputs, ...) are worked out first,
///    from the registers as they are before the edge. AB, DO and WE are among them, so
///    after Tick they hold what was on the bus during the cycle that has just ended:
///    that is what the memory sees at the edge.
///  - The "always @(posedge clk)" blocks write to <c>n</c>, a copy of the registers, and
///    read only from <c>c</c>, the registers as they were. That is what non-blocking
///    assignments (&lt;=) do: every flip-flop takes its new value from the old ones.
///  - The reset is asynchronous (posedge reset) for the state, and synchronous for the rest.
///  - The 'x' (don't care) values are 0.
///
/// Where it differs from cpu.v: interrupts are polled at the start of an instruction's last cycle, and
/// not at all during a BRK or interrupt sequence; an NMI that arrives late in a BRK sequence is not lost, B is
/// pushed as 1 by BRK and 0 by an interrupt whatever the lines do, an IRQ sees the change of I
/// by CLI and SEI one instruction late, the byte after a BRK cannot BCD adjust S, an ADC
/// right after SED, CLD or PLP uses the new D, and PHA and PHP write in their third cycle instead of
/// during the next opcode fetch.
/// NmosBehavior and DecimalEnabled select the kind of 6502.
/// The reset follows the W65C02S. It is 7 cycles, 2 dummy
/// reads at PC (states RST0, RST1), 3 stack cycles that read instead of write (S still
/// drops by 3) and the vector at $FFFC/$FFFD; the opcode fetch is cycle 8. I is set and
/// D is cleared.
/// </summary>
public sealed class Cpu
{
    private const int SelA = 0, SelS = 1, SelX = 2, SelY = 3;

    // ALU operations
    private const byte OpOr = 0b1100, OpAnd = 0b1101, OpEor = 0b1110,
                       OpAdd = 0b0011, OpSub = 0b0111, OpRol = 0b1011, OpA = 0b1111;

    private const byte ZeroPage = 0x00, StackPage = 0x01;

    // ---------------------------------------------------------------- registers

    private struct Regs
    {
        public ushort PC;                 // Program Counter
        public byte ABL, ABH;             // Address Bus Register LSB / MSB
        public byte DIHold;               // Hold for Data In
        public byte IRHold;               // Hold for Instruction register
        public bool IRHoldValid;          // Valid instruction in IRHOLD
        public byte A, S, X, Y;           // AXYS[0..3]
        public bool C, Z, I, D, V, N;     // the flags
        public bool NmiEdge, Nmi1;        // captured NMI edge, delayed NMI signal
        public bool IrqPoll1, IrqPoll2;   // IRQ as it was one and two cycles ago
        public bool NmiPoll1, NmiPoll2;   // a waiting NMI, as it was one and two cycles ago
        public State State;

        // control signals, loaded at the DECODE state and used later
        public byte SrcReg, DstReg;       // source / destination register index
        public bool IndexY;               // Y is the index register rather than X
        public bool LoadReg;              // loading a register (A, X, Y, S) in this instruction
        public bool Inc;                  // increment
        public bool WriteBack;            // memory is read/modified/written
        public bool LoadOnly;             // LDA/LDX/LDY
        public bool Store;                // STA/STX/STY
        public bool AdcSbc;               // doing ADC/SBC
        public bool Compare;              // doing CMP/CPY/CPX
        public bool Shift;                // doing shift/rotate
        public bool Rotate;               // doing rotate (no shift)
        public bool Backwards;            // backwards branch
        public byte CondCode;             // condition code bits from instruction
        public bool ShiftRight;           // instruction ALU shift/rotate right
        public byte Op;                   // main ALU operation for the instruction
        public bool AdcBcd;               // ALU should do BCD style carry
        public bool AdjBcd;               // results should be BCD adjusted

        // flip flops to remember that we're doing a special instruction
        public bool BitIns, Plp, Php, Clc, Sec, Cld, Sed, Cli, Sei, Clv, Brk;
        public bool Interrupted;          // this BRK sequence is an IRQ or NMI, not a BRK instruction
        public bool Res;                  // in reset

        public readonly byte Get(int sel) => sel switch { SelA => A, SelS => S, SelX => X, _ => Y };

        public void Set(int sel, byte value)
        {
            switch (sel)
            {
                case SelA: A = value; break;
                case SelS: S = value; break;
                case SelX: X = value; break;
                default: Y = value; break;
            }
        }
    }

    private Regs _r;                       // the registers
    private readonly Alu _alu = new();

    // ------------------------------------------------------------- what you can look at

    /// <summary>AB: address bus, during the cycle that has just ended.</summary>
    public ushort AB { get; private set; }
    /// <summary>DO: data out (write bus), during the cycle that has just ended.</summary>
    public byte DO { get; private set; }
    /// <summary>WE: write enable, during the cycle that has just ended.</summary>
    public bool WE { get; private set; }

    /// <summary>
    /// Whether ADC and SBC do BCD arithmetic when D is set. True for a 6502; false for the NES's
    /// 2A03, which has no decimal mode. D itself works either way: SED, CLD, PHP, PLP and RTI.
    /// </summary>
    public bool DecimalEnabled { get; init; } = true;

    /// <summary>
    /// False: the bus behaves as in cpu.v, which on these points is like a 65C02. True: as an NMOS 6502 or 2A03:
    /// JMP ($xxFF) takes its high byte from $xx00, and INC, DEC and shifts on memory write
    /// the old value before the new one, where a 65C02 reads it a second time.
    /// </summary>
    public bool NmosBehavior { get; init; }

    public ushort PC => _r.PC;
    public byte A => _r.A;
    public byte X => _r.X;
    public byte Y => _r.Y;
    public byte S => _r.S;
    public State State => _r.State;

    /// <summary>
    /// True after a successful decode cycle commits the preceding instruction's results.
    /// The next opcode has already been fetched and decoded; the boundary is retained while stalled.
    /// </summary>
    public bool IsAtInstructionBoundary { get; private set; }

    public bool C => _r.C;
    public bool Z => _r.Z;
    public bool I => _r.I;
    public bool D => _r.D;
    public bool V => _r.V;
    public bool N => _r.N;

    /// <summary>P = { N, V, 1, 1, D, I, Z, C }</summary>
    public byte P => PackP(_r);

    private static byte PackP(in Regs r) =>
        (byte)((r.N ? 0x80 : 0) | (r.V ? 0x40 : 0) | 0x30 | (r.D ? 0x08 : 0) |
               (r.I ? 0x04 : 0) | (r.Z ? 0x02 : 0) | (r.C ? 0x01 : 0));

    // ------------------------------------------------------------------ instruction decode

    /// <summary>A bit pattern like the ones of casex: 0, 1, or x for "don't care".</summary>
    private readonly struct Pat
    {
        private readonly byte _mask, _value;

        public Pat(string pattern)
        {
            int mask = 0, value = 0, bits = 0;
            foreach (char ch in pattern)
            {
                if (ch == '_') continue;
                mask <<= 1;
                value <<= 1;
                bits++;
                if (ch == '0') mask |= 1;
                else if (ch == '1') { mask |= 1; value |= 1; }
                else if (ch != 'x') throw new ArgumentException($"bad pattern {pattern}");
            }
            if (bits != 8) throw new ArgumentException($"bad pattern {pattern}");
            _mask = (byte)mask;
            _value = (byte)value;
        }

        public bool Matches(byte ir) => (ir & _mask) == _value;
    }

    private static Pat[] Pats(params string[] patterns) => Array.ConvertAll(patterns, p => new Pat(p));

    private static bool Any(Pat[] set, byte ir)
    {
        foreach (var p in set)
            if (p.Matches(ir)) return true;
        return false;
    }

    // The first pattern that fits wins, as in a casex. If none fits, the state stays as it is.
    private static readonly (Pat Pattern, State Next)[] DecodeTable =
    {
        (new Pat("0000_0000"), State.BRK0),
        (new Pat("0010_0000"), State.JSR0),
        (new Pat("0010_1100"), State.ABS0),    // BIT abs
        (new Pat("0100_0000"), State.RTI0),
        (new Pat("0100_1100"), State.JMP0),
        (new Pat("0110_0000"), State.RTS0),
        (new Pat("0110_1100"), State.JMPI0),
        (new Pat("0x00_1000"), State.PUSH0),
        (new Pat("0x10_1000"), State.PULL0),
        (new Pat("0xx1_1000"), State.REG),     // CLC, SEC, CLI, SEI
        (new Pat("1xx0_00x0"), State.FETCH),   // IMM
        (new Pat("1xx0_1100"), State.ABS0),    // X/Y abs
        (new Pat("1xxx_1000"), State.REG),     // DEY, TYA, ...
        (new Pat("xxx0_0001"), State.INDX0),
        (new Pat("xxx0_01xx"), State.ZP0),
        (new Pat("xxx0_1001"), State.FETCH),   // IMM
        (new Pat("xxx0_1101"), State.ABS0),    // even E column
        (new Pat("xxx0_1110"), State.ABS0),    // even E column
        (new Pat("xxx1_0000"), State.BRA0),    // odd 0 column
        (new Pat("xxx1_0001"), State.INDY0),   // odd 1 column
        (new Pat("xxx1_01xx"), State.ZPX0),    // odd 4,5,6,7 columns
        (new Pat("xxx1_1001"), State.ABSX0),   // odd 9 column
        (new Pat("xxx1_11xx"), State.ABSX0),   // odd C, D, E, F columns
        (new Pat("xxxx_1010"), State.REG),     // <shift> A, TXA, ...  NOP
    };

    private static readonly Pat[] LoadRegPats = Pats(
        "0xx01010",   // ASLA, ROLA, LSRA, RORA
        "0xxxxx01",   // ORA, AND, EOR, ADC
        "100x10x0",   // DEY, TYA, TXA, TXS
        "1010xxx0",   // LDA/LDX/LDY
        "10111010",   // TSX
        "1011x1x0",   // LDX/LDY
        "11001010",   // DEX
        "1x1xxx01",   // LDA, SBC
        "xxx01000");  // DEY, TAY, INY, INX

    private static readonly Pat[] DstXPats = Pats("1110_1000", "1100_1010", "101x_xx10");   // INX, DEX, LDX, TAX, TSX
    private static readonly Pat[] DstSPats = Pats("0x00_1000", "1001_1010");                // PHP, PHA, TXS
    private static readonly Pat[] DstYPats = Pats("1x00_1000", "101x_x100", "1010_x000");   // DEY, DEX, LDY, TAY

    private static readonly Pat[] SrcSPats = Pats("1011_1010");                                          // TSX
    private static readonly Pat[] SrcXPats = Pats("100x_x110", "100x_1x10", "1110_xx00", "1100_1010");  // STX, TXA, TXS, INX, CPX, DEX
    private static readonly Pat[] SrcYPats = Pats("100x_x100", "1001_1000", "1100_xx00", "1x00_1000");  // STY, TYA, CPY, DEY, INY

    private static readonly Pat[] IndexYPats = Pats("xxx1_0001", "10x1_x110", "xxxx_1001");   // INDY, LDX/STX zpg/abs,Y, abs,Y
    private static readonly Pat[] StorePats = Pats("100x_x1x0", "100x_xx01");                  // STX, STY, STA
    private static readonly Pat[] WriteBackPats = Pats("0xxx_x110", "11xx_x110");              // ASL, ROL, LSR, ROR, DEC/INC
    private static readonly Pat[] LoadOnlyPats = Pats("101x_xxxx");                            // LDA, LDX, LDY
    private static readonly Pat[] IncPats = Pats("111x_x110", "11x0_1000");                    // INC, INX, INY
    private static readonly Pat[] AdcSbcPats = Pats("x11x_xx01");                              // SBC, ADC
    private static readonly Pat[] AdcPats = Pats("011x_xx01");                                 // ADC
    private static readonly Pat[] ShiftPats = Pats("0xxx_x110", "0xxx_1010");                  // ASL, ROL, LSR, ROR
    private static readonly Pat[] ComparePats = Pats("11x0_0x00", "11x0_1100", "110x_xx01");   // CPX, CPY, CMP
    private static readonly Pat[] ShiftRightPats = Pats("01xx_xx10");                          // ROR, LSR
    private static readonly Pat[] RotatePats = Pats("0x1x_1010", "0x1x_x110");                 // ROL A, ROR A, ROR, ROL
    private static readonly Pat[] OpRolPats = Pats("00xx_xx10");                               // ROL, ASL
    private static readonly Pat[] OpAndPats = Pats("0010_x100");                               // BIT zp/abs
    private static readonly Pat[] OpAPats = Pats("01xx_xx10");                                 // ROR, LSR
    private static readonly Pat[] OpSubPats = Pats(
        "1000_1000",   // DEY
        "1100_1010",   // DEX
        "110x_x110",   // DEC
        "11xx_xx01",   // CMP, SBC
        "11x0_0x00",   // CPX, CPY (imm, zpg)
        "11x0_1100");  // CPX, CPY (abs)
    private static readonly Pat[] OpLogicPats = Pats("010x_xx01", "00xx_xx01");                // EOR, ORA, AND
    private static readonly Pat[] BitInsPats = Pats("0010_x100");                              // BIT zp/abs

    // -------------------------------------------------------------------------- the clock

    /// <summary>
    /// One rising edge of the clock.
    /// </summary>
    /// <param name="di">DI: the byte the memory shows now (for the address of the cycle before)</param>
    /// <param name="irq">IRQ, level triggered</param>
    /// <param name="nmi">NMI, an edge is remembered</param>
    /// <param name="rdy">RDY: when false the CPU waits</param>
    /// <param name="reset">reset: the program starts again from the reset vector</param>
    public void Tick(byte di, bool irq, bool nmi, bool rdy, bool reset)
    {
        // The state has an asynchronous reset: it goes to RST0 as soon as reset is seen.
        // (cpu.v goes straight to BRK0; RST0/RST1 add the two dummy cycles of an NMOS 6502.)
        if (reset) _r.State = State.RST0;

        Regs c = _r;     // before the edge
        Regs n = c;      // after the edge; the non-blocking assignments go here
        State st = c.State;

        // What the ALU shows now: its registers, loaded at the previous edge.
        byte add = _alu.Out;
        bool co = _alu.CO;
        bool hc = _alu.HC;
        bool az = _alu.Z;
        bool av = _alu.V;
        bool an = _alu.N;

        byte dimux = rdy ? di : c.DIHold;                       // DIMUX = ~RDY ? DIHOLD : DI

        // An instruction takes an interrupt that was there at the start of its last cycle. The decision
        // falls two cycles later, when the next opcode is decoded: hence the IRQ and NMI of then.
        // A BRK, interrupt or reset sequence takes none, so the handler always runs its first instruction.
        bool nmiWaiting = c.NmiEdge || (nmi && !c.Nmi1);
        bool interrupt = st == State.DECODE && !c.Brk && !c.Res && ((!c.I && c.IrqPoll2) || c.NmiPoll2);

        // IR register/mux: a pending interrupt makes the opcode a BRK
        byte ir = interrupt ? (byte)0 : (c.IRHoldValid ? c.IRHold : dimux);

        byte pch = (byte)(c.PC >> 8);
        byte pcl = (byte)c.PC;
        byte p = PackP(c);

        // ------------------------------------------------ register select
        int regsel = st switch
        {
            State.INDY1 or State.INDX0 or State.ZPX0 or State.ABSX0
                => c.IndexY ? SelY : SelX,

            State.DECODE => c.DstReg,

            State.BRK0 or State.BRK3 or State.JSR0 or State.JSR2 or
            State.PULL0 or State.PULL1 or State.PUSH1 or State.RTI0 or
            State.RTI3 or State.RTS0 or State.RTS2
                => SelS,

            _ => c.SrcReg,
        };
        byte regfile = c.Get(regsel);

        // ------------------------------------------------ program counter: PC_temp and PC_inc
        ushort pcTemp;
        switch (st)
        {
            case State.DECODE:
                pcTemp = interrupt ? (ushort)((c.ABH << 8) | c.ABL) : c.PC;
                break;
            case State.JMP1:
            case State.JMPI1:
            case State.JSR3:
            case State.RTS3:
            case State.RTI4:
                pcTemp = (ushort)((dimux << 8) | add);
                break;
            case State.BRA1:
                pcTemp = (ushort)((c.ABH << 8) | add);
                break;
            case State.BRA2:
                pcTemp = (ushort)((add << 8) | pcl);
                break;
            case State.BRK2:
                pcTemp = c.Res ? (ushort)0xfffc : nmiWaiting ? (ushort)0xfffa : (ushort)0xfffe;
                break;
            default:
                pcTemp = c.PC;
                break;
        }

        bool pcInc;
        switch (st)
        {
            case State.DECODE:
                pcInc = !interrupt;
                break;
            case State.ABS0:
            case State.ABSX0:
            case State.FETCH:
            case State.BRA0:
            case State.BRA2:
            case State.BRK3:
            case State.JMPI1:
            case State.JMP1:
            case State.RTI4:
            case State.RTS3:
                pcInc = true;
                break;
            case State.BRA1:
                pcInc = co == c.Backwards;                      // CO ^~ backwards
                break;
            default:
                pcInc = false;
                break;
        }

        // ------------------------------------------------ address generator
        ushort ab;
        switch (st)
        {
            case State.ABSX1:
            case State.INDX3:
            case State.INDY2:
            case State.JMP1:
            case State.JMPI1:
            case State.RTI4:
            case State.ABS1:
                ab = (ushort)((dimux << 8) | add);
                break;

            case State.BRA2:
            case State.INDY3:
            case State.ABSX2:
                ab = (ushort)((add << 8) | c.ABL);
                break;

            case State.BRA1:
                ab = (ushort)((c.ABH << 8) | add);
                break;

            case State.JSR0:
            case State.RTS0:
            case State.RTI0:
            case State.BRK0:
                ab = (ushort)((StackPage << 8) | regfile);
                break;

            case State.PUSH0:                                   // regfile is A, the data
                ab = (ushort)((StackPage << 8) | c.S);
                break;

            case State.BRK1:
            case State.JSR1:
            case State.PULL1:
            case State.RTS1:
            case State.RTS2:
            case State.RTI1:
            case State.RTI2:
            case State.RTI3:
            case State.BRK2:
                ab = (ushort)((StackPage << 8) | add);
                break;

            case State.INDY1:
            case State.INDX1:
            case State.ZPX1:
            case State.INDX2:
                ab = (ushort)((ZeroPage << 8) | add);
                break;

            case State.ZP0:
            case State.INDY0:
                ab = (ushort)((ZeroPage << 8) | dimux);
                break;

            case State.REG:
            case State.READ:
            case State.WRITE:
            case State.PUSH1:                                   // ABH/ABL still hold the next opcode's address
                ab = (ushort)((c.ABH << 8) | c.ABL);
                break;

            default:
                ab = c.PC;
                break;
        }

        // ------------------------------------------------ data out MUX
        byte dout;
        switch (st)
        {
            case State.WRITE:
                dout = add;
                break;
            case State.READ:                                    // only written if NmosBehavior
                dout = dimux;
                break;
            case State.JSR0:
            case State.BRK0:
                dout = pch;
                break;
            case State.JSR1:
            case State.BRK1:
                dout = pcl;
                break;
            case State.PUSH0:
                dout = c.Php ? p : regfile;
                break;
            case State.BRK2:
                dout = c.Interrupted ? (byte)(p & 0b1110_1111) : p;   // B is clear for an interrupt
                break;
            default:
                dout = regfile;
                break;
        }

        // ------------------------------------------------ write enable
        bool we;
        switch (st)
        {
            case State.BRK0:
            case State.BRK1:
            case State.BRK2:
                we = !c.Res;       // a reset's three "pushes" are reads, but S still drops by 3
                break;
            case State.JSR0:
            case State.JSR1:
            case State.PUSH0:
            case State.WRITE:
                we = true;
                break;
            case State.READ:       // NMOS: the old value is written back while the ALU works
                we = NmosBehavior;
                break;
            case State.INDX3:      // only if doing a STA, STX or STY
            case State.INDY3:
            case State.ABSX2:
            case State.ABS1:
            case State.ZPX1:
            case State.ZP0:
                we = c.Store;
                break;
            default:
                we = false;
                break;
        }

        // ------------------------------------------------ register file write
        bool writeRegister;
        switch (st)
        {
            case State.DECODE:
                writeRegister = c.LoadReg && !c.Plp;
                break;
            case State.PULL1:
            case State.RTS2:
            case State.RTI3:
            case State.BRK3:
            case State.JSR0:
            case State.JSR2:
                writeRegister = true;
                break;
            default:
                writeRegister = false;
                break;
        }

        // BCD adjust: the term added to ADD[3:0] and ADD[7:4]
        //   adj_bcd: ADC/SBC with D=1,  adc_bcd: ADC with D=1
        byte adjL = c.AdjBcd ? (c.AdcBcd ? (hc ? (byte)6 : (byte)0) : (hc ? (byte)0 : (byte)10)) : (byte)0;
        byte adjH = c.AdjBcd ? (c.AdcBcd ? (co ? (byte)6 : (byte)0) : (co ? (byte)0 : (byte)10)) : (byte)0;

        // ------------------------------------------------ ALU control
        byte aluOp;
        switch (st)
        {
            case State.READ:
            case State.FETCH:
            case State.REG:
                aluOp = c.Op;
                break;
            case State.BRA1:
                aluOp = c.Backwards ? OpSub : OpAdd;
                break;
            case State.DECODE:
            case State.ABS1:
                aluOp = 0;                                      // don't care
                break;
            case State.PUSH1:
            case State.BRK0:
            case State.BRK1:
            case State.BRK2:
            case State.JSR0:
            case State.JSR1:
                aluOp = OpSub;
                break;
            default:
                aluOp = OpAdd;
                break;
        }

        bool aluShiftRight = (st == State.FETCH || st == State.REG || st == State.READ)
                             && c.ShiftRight;

        // ALU A input
        byte ai;
        switch (st)
        {
            case State.JSR1:
            case State.RTS1:
            case State.RTI1:
            case State.RTI2:
            case State.BRK1:
            case State.BRK2:
            case State.INDX1:
                ai = add;
                break;
            case State.REG:
            case State.ZPX0:
            case State.INDX0:
            case State.ABSX0:
            case State.RTI0:
            case State.RTS0:
            case State.JSR0:
            case State.JSR2:
            case State.BRK0:
            case State.PULL0:
            case State.INDY1:
            case State.PUSH1:
                ai = regfile;
                break;
            case State.BRA0:
            case State.READ:
                ai = dimux;
                break;
            case State.BRA1:
                ai = c.ABH;                                     // don't use PCH in case we're...
                break;
            case State.FETCH:
                ai = c.LoadOnly ? (byte)0 : regfile;
                break;
            default:                                            // includes DECODE, ABS1 (don't care)
                ai = 0;
                break;
        }

        // ALU B input
        byte bi;
        switch (st)
        {
            case State.BRA1:
            case State.RTS1:
            case State.RTI0:
            case State.RTI1:
            case State.RTI2:
            case State.INDX1:
            case State.READ:
            case State.REG:
            case State.JSR0:
            case State.JSR1:
            case State.JSR2:
            case State.BRK0:
            case State.BRK1:
            case State.BRK2:
            case State.PUSH1:
            case State.PULL0:
            case State.RTS0:
                bi = 0x00;
                break;
            case State.BRA0:
                bi = pcl;
                break;
            case State.DECODE:
            case State.ABS1:
                bi = 0;                                         // don't care
                break;
            default:
                bi = dimux;
                break;
        }

        // ALU carry in
        bool ci;
        switch (st)
        {
            case State.INDY2:
            case State.BRA1:
            case State.ABSX1:
                ci = co;
                break;
            case State.DECODE:
            case State.ABS1:
                ci = false;                                     // don't care
                break;
            case State.READ:
            case State.REG:
                ci = c.Rotate ? c.C : c.Shift ? false : c.Inc;
                break;
            case State.FETCH:
                ci = c.Rotate ? c.C :
                     c.Compare ? true :
                     (c.Shift || c.LoadOnly) ? false : c.C;
                break;
            case State.PULL0:
            case State.RTI0:
            case State.RTI1:
            case State.RTI2:
            case State.RTS0:
            case State.RTS1:
            case State.INDY0:
            case State.INDX1:
                ci = true;
                break;
            default:
                ci = false;
                break;
        }

        bool aluBcd = c.AdcBcd && st == State.FETCH;

        // ------------------------------------------------ branch condition
        bool condTrue = c.CondCode switch
        {
            0b000 => !c.N,
            0b001 => c.N,
            0b010 => !c.V,
            0b011 => c.V,
            0b100 => !c.C,
            0b101 => c.C,
            0b110 => !c.Z,
            _ => c.Z,
        };

        // ==================================================================================
        // The clock edge: everything below writes to n, and reads only c and the values above.
        // ==================================================================================

        // Set new PC
        if (rdy)
        {
            n.PC = (ushort)(pcTemp + (pcInc ? 1 : 0));
            if (NmosBehavior && st == State.JMPI1)              // no carry into the high byte of the pointer
                n.PC = (ushort)((pcTemp & 0xFF00) | (n.PC & 0x00FF));
        }

        // ABH/ABL: the previous address bus state, kept to free the source of the address
        if (st != State.PUSH0 && st != State.PUSH1 && rdy &&
            st != State.PULL0 && st != State.PULL1 && st != State.PULL2)
        {
            n.ABL = (byte)ab;
            n.ABH = (byte)(ab >> 8);
        }

        // BCD adjust flag
        n.AdjBcd = c.AdcSbc && c.D && DecimalEnabled;

        // write to a register. Usually this is the (BCD corrected) output of the ALU, but
        // in case of JSR0 the S register temporarily stores the PCL.
        if (writeRegister && rdy)
        {
            byte value = st == State.JSR0
                ? dimux
                : (byte)((((add >> 4) + adjH) & 0xF) << 4 | (((add & 0xF) + adjL) & 0xF));
            n.Set(regsel, value);
        }

        // ---- Processor Status Register update

        // C flag: ADC/SBC, shift/rotate, compare
        if (c.Shift && st == State.WRITE)
            n.C = co;
        else if (st == State.RTI2)
            n.C = (dimux & 0x01) != 0;
        else if (!c.WriteBack && st == State.DECODE)
        {
            if (c.AdcSbc || c.Shift || c.Compare)
                n.C = co;
            else if (c.Plp)
                n.C = (add & 0x01) != 0;
            else
            {
                if (c.Sec) n.C = true;
                if (c.Clc) n.C = false;
            }
        }

        // Z flag: when writing A, X, Y, memory, or when doing compare
        if (st == State.WRITE)
            n.Z = az;
        else if (st == State.RTI2)
            n.Z = (dimux & 0x02) != 0;
        else if (st == State.DECODE)
        {
            if (c.Plp)
                n.Z = (add & 0x02) != 0;
            else if ((c.LoadReg && regsel != SelS) || c.Compare || c.BitIns)
                n.Z = az;
        }

        // N flag
        if (st == State.WRITE)
            n.N = an;
        else if (st == State.RTI2)
            n.N = (dimux & 0x80) != 0;
        else if (st == State.DECODE)
        {
            if (c.Plp)
                n.N = (add & 0x80) != 0;
            else if ((c.LoadReg && regsel != SelS) || c.Compare)
                n.N = an;
        }
        else if (st == State.FETCH && c.BitIns)
            n.N = (dimux & 0x80) != 0;

        // I flag. CLI, SEI and PLP change it while the next opcode is decoded, so the interrupt check
        // of that cycle still sees the old I. A stalled cycle must not change it early (hence rdy).
        if (st == State.BRK3)
            n.I = true;
        else if (st == State.RTI2)
            n.I = (dimux & 0x04) != 0;
        else if (st == State.DECODE && rdy)
        {
            if (c.Sei) n.I = true;
            if (c.Cli) n.I = false;
            if (c.Plp) n.I = (add & 0x04) != 0;
        }

        // D flag (not in cpu.v: a W65C02S clears D on reset, where an NMOS 6502 leaves it)
        if (st == State.BRK3 && c.Res)
            n.D = false;
        else if (st == State.RTI2)
            n.D = (dimux & 0x08) != 0;
        else if (st == State.DECODE)
        {
            if (c.Sed) n.D = true;
            if (c.Cld) n.D = false;
            if (c.Plp) n.D = (add & 0x08) != 0;
        }

        // V flag
        if (st == State.RTI2)
            n.V = (dimux & 0x40) != 0;
        else if (st == State.DECODE)
        {
            if (c.AdcSbc) n.V = av;
            if (c.Clv) n.V = false;
            if (c.Plp) n.V = (add & 0x40) != 0;
        }
        else if (st == State.FETCH && c.BitIns)
            n.V = (dimux & 0x40) != 0;

        // ---- instruction decoder

        // IRHOLD: the previous DI value is kept in PULL0 (the opcode was prefetched)
        if (reset)
            n.IRHoldValid = false;
        else if (rdy)
        {
            if (st == State.PULL0)
            {
                n.IRHold = dimux;
                n.IRHoldValid = true;
            }
            else if (st == State.DECODE)
                n.IRHoldValid = false;
        }

        if (rdy)
            n.DIHold = di;

        // microcode state machine (the reset of the state is asynchronous: see the top)
        if (reset)
            n.State = State.RST1;   // a held clock runs RST0; the first clock after release runs RST1
        else if (rdy)
            n.State = NextState(st, ir, c, co, condTrue);

        // in reset
        if (reset)
            n.Res = true;
        else if (st == State.DECODE && rdy)
            n.Res = false;

        // The control signals: loaded at DECODE, used by the later states
        if (st == State.DECODE && rdy)
        {
            n.LoadReg = Any(LoadRegPats, ir);

            n.DstReg = Any(DstXPats, ir) ? (byte)SelX :
                       Any(DstSPats, ir) ? (byte)SelS :
                       Any(DstYPats, ir) ? (byte)SelY : (byte)SelA;

            n.SrcReg = Any(SrcSPats, ir) ? (byte)SelS :
                       Any(SrcXPats, ir) ? (byte)SelX :
                       Any(SrcYPats, ir) ? (byte)SelY : (byte)SelA;

            n.IndexY = Any(IndexYPats, ir);
            n.Store = Any(StorePats, ir);
            n.WriteBack = Any(WriteBackPats, ir);
            n.LoadOnly = Any(LoadOnlyPats, ir);
            n.Inc = Any(IncPats, ir);
            n.Shift = Any(ShiftPats, ir);
            n.Compare = Any(ComparePats, ir);
            n.ShiftRight = Any(ShiftRightPats, ir);
            n.Rotate = Any(RotatePats, ir);

            n.Op = Any(OpRolPats, ir) ? OpRol :
                   Any(OpAndPats, ir) ? OpAnd :
                   Any(OpAPats, ir) ? OpA :
                   Any(OpSubPats, ir) ? OpSub :
                   Any(OpLogicPats, ir) ? (byte)(0b1100 | ((ir >> 5) & 3)) :   // { 2'b11, IR[6:5] }
                   OpAdd;

            n.BitIns = Any(BitInsPats, ir);

            // special instructions
            n.Php = ir == 0x08;
            n.Clc = ir == 0x18;
            n.Plp = ir == 0x28;
            n.Sec = ir == 0x38;
            n.Cli = ir == 0x58;
            n.Sei = ir == 0x78;
            n.Clv = ir == 0xb8;
            n.Cld = ir == 0xd8;
            n.Sed = ir == 0xf8;
            n.Brk = ir == 0x00;
            n.Interrupted = interrupt;
        }

        // ADC/SBC and ADC with decimal flag: cleared in BRK0, because a reset gets there without a DECODE.
        // (cpu.v loads them from IR there, which for a BRK is the byte after it: an ADC or SBC opcode
        // would BCD adjust S.)
        if (st == State.BRK0 && rdy)
        {
            n.AdcSbc = false;
            n.AdcBcd = false;
        }
        else if (st == State.DECODE && rdy)
        {
            n.AdcSbc = Any(AdcSbcPats, ir);
            n.AdcBcd = Any(AdcPats, ir) && n.D && DecimalEnabled;   // n.D: SED, CLD or PLP may be changing D in this cycle
        }

        if (rdy)
        {
            n.Backwards = (dimux & 0x80) != 0;
            n.CondCode = (byte)(ir >> 5);
        }

        // NMI edge detector. The edge is used up in BRK2, where the vector is chosen: one that comes
        // later is kept for after this sequence. (cpu.v clears it in BRK3, and loses that one.)
        n.Nmi1 = nmi;
        n.NmiEdge = nmiWaiting;

        // The interrupt poll: a short history of the lines, for the decision at DECODE. On an NMOS 6502 a taken branch that stays on its page does not poll in its
        // last cycle, so there the older poll is kept.
        if (rdy)
        {
            bool keepPoll = NmosBehavior && st == State.BRA1 && n.State == State.DECODE;
            n.IrqPoll1 = irq;
            n.NmiPoll1 = nmiWaiting;
            n.IrqPoll2 = keepPoll ? c.IrqPoll2 : c.IrqPoll1;
            n.NmiPoll2 = keepPoll ? c.NmiPoll2 : c.NmiPoll1;

            if (st == State.BRK2)
                n.NmiEdge = n.NmiPoll1 = n.NmiPoll2 = false;
        }

        // The ALU has its own clock edge, with the inputs worked out above.
        _alu.Tick(aluOp, aluShiftRight, ai, bi, ci, aluBcd, rdy);

        // The bus of the cycle that has just ended
        AB = ab;
        DO = dout;
        WE = we;

        if (reset)
            IsAtInstructionBoundary = false;
        else if (rdy)
            IsAtInstructionBoundary = st == State.DECODE && n.State != State.DECODE;

        _r = n;
    }

    /// <summary>The "case( state )" of the microcode state machine.</summary>
    private static State NextState(State st, byte ir, in Regs c, bool co, bool condTrue)
    {
        switch (st)
        {
            case State.DECODE:
                foreach (var (pattern, next) in DecodeTable)
                    if (pattern.Matches(ir)) return next;
                return st;                                      // no pattern fits: stay

            case State.ZP0: return c.WriteBack ? State.READ : State.FETCH;

            case State.ZPX0: return State.ZPX1;
            case State.ZPX1: return c.WriteBack ? State.READ : State.FETCH;

            case State.ABS0: return State.ABS1;
            case State.ABS1: return c.WriteBack ? State.READ : State.FETCH;

            case State.ABSX0: return State.ABSX1;
            case State.ABSX1: return (co || c.Store || c.WriteBack) ? State.ABSX2 : State.FETCH;
            case State.ABSX2: return c.WriteBack ? State.READ : State.FETCH;

            case State.INDX0: return State.INDX1;
            case State.INDX1: return State.INDX2;
            case State.INDX2: return State.INDX3;
            case State.INDX3: return State.FETCH;

            case State.INDY0: return State.INDY1;
            case State.INDY1: return State.INDY2;
            case State.INDY2: return (co || c.Store) ? State.INDY3 : State.FETCH;
            case State.INDY3: return State.FETCH;

            case State.READ: return State.WRITE;
            case State.WRITE: return State.FETCH;
            case State.FETCH: return State.DECODE;

            case State.REG: return State.DECODE;

            case State.PUSH0: return State.PUSH1;
            case State.PUSH1: return State.DECODE;

            case State.PULL0: return State.PULL1;
            case State.PULL1: return State.PULL2;
            case State.PULL2: return State.DECODE;

            case State.JSR0: return State.JSR1;
            case State.JSR1: return State.JSR2;
            case State.JSR2: return State.JSR3;
            case State.JSR3: return State.FETCH;

            case State.RTI0: return State.RTI1;
            case State.RTI1: return State.RTI2;
            case State.RTI2: return State.RTI3;
            case State.RTI3: return State.RTI4;
            case State.RTI4: return State.DECODE;

            case State.RTS0: return State.RTS1;
            case State.RTS1: return State.RTS2;
            case State.RTS2: return State.RTS3;
            case State.RTS3: return State.FETCH;

            case State.BRA0: return condTrue ? State.BRA1 : State.DECODE;
            case State.BRA1: return (co != c.Backwards) ? State.BRA2 : State.DECODE;
            case State.BRA2: return State.DECODE;

            case State.JMP0: return State.JMP1;
            case State.JMP1: return State.DECODE;

            case State.JMPI0: return State.JMPI1;
            case State.JMPI1: return State.JMP0;

            case State.BRK0: return State.BRK1;
            case State.BRK1: return State.BRK2;
            case State.BRK2: return State.BRK3;
            case State.BRK3: return State.JMP0;

            case State.RST0: return State.RST1;
            case State.RST1: return State.BRK0;

            default: return st;
        }
    }
}