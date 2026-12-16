using Arlet.Cpu6502;

namespace BenEater;

// Ben Eater's 6502 computer: a processor, 16K of RAM, a 65C22 VIA with the LCD
// on its ports, and a 32K ROM.
//
//   $0000-$3FFF   RAM     A15=0 A14=0         (a 62256: 32K chip, 16K used)
//   $4000-$5FFF   nothing yet                 ($5000: the 65C51 ACIA, later videos)
//   $6000-$7FFF   VIA     A15=0 A14=1 A13=1   (16 registers, repeated)
//   $8000-$FFFF   ROM     A15=1               (an AT28C256: all 32K)
//
// The processor is Arlet Ottens' 6502 core (Cpu/Arlet), translated from Verilog.
// One Tick is one clock and one bus cycle: the core puts out an address (AB),
// write enable (WE) and data (DO); the computer then does that read or write,
// lets the cycle pass for the VIA and the LCD, and sets the IRQ line from the VIA
// for the next tick. The core wants a synchronous memory: the byte read in one
// cycle goes to the core on the next tick.
//
// Ben's board has a W65C02S. Arlet's core is an NMOS 6502 with the documented
// instructions only, so the 65C02-only instructions (BRA, PHX/PLX, PHY/PLY, STZ,
// TRB/TSB, INC A/DEC A, (zp)) and the undocumented NMOS ones do something else
// here. The reset does follow the W65C02S: 7 cycles, no stack writes, I set, D cleared.
public sealed class BenEaterComputer
{
    public const int RomSize = 0x8000;

    private readonly byte[] _ram = new byte[0x4000];
    private readonly byte[] _rom;

    private byte _dataIn;   // the byte on the data bus at the end of the last cycle: the core's DI on the next tick

    public Cpu Cpu { get; } = new();
    public Via6522 Via { get; } = new();
    public Lcd44780 Lcd { get; } = new();
    public LcdWiring Wiring { get; }

    /// <summary>The button on CA1, pressed when true.</summary>
    public bool Button
    {
        get => !Via.Ca1;
        set => Via.Ca1 = !value;
    }

    /// <summary>Clock cycles (= ticks = bus cycles) so far, reset included.</summary>
    public long Cycles { get; private set; }

    /// <summary>The address of the instruction being executed: the opcode most recently decoded.</summary>
    public ushort InstructionAddress { get; private set; }

    /// <summary>The data bus at the end of the last cycle: the byte read, or the byte written.</summary>
    public byte DataBus => _dataIn;

    /// <param name="rom">32,768 bytes, the first at $8000: the a.out of vasm -Fbin.</param>
    public BenEaterComputer(byte[] rom, LcdWiring? wiring = null)
    {
        if (rom.Length != RomSize)
            throw new ArgumentException($"Ben Eater's ROM is {RomSize:N0} bytes, this one is {rom.Length:N0}", nameof(rom));
        _rom = (byte[])rom.Clone();
        Wiring = wiring ?? LcdWiring.EightBit;
        Lcd.SimulateBusy = true;   // a 1 MHz program must wait for the LCD, as on the real board

        Via.PinsChanged += ConnectLcd;
        Reset();
    }

    public static BenEaterComputer FromBinFile(string path, LcdWiring? wiring = null) =>
        new(File.ReadAllBytes(path), wiring);

    /// <summary>
    /// The reset button: the VIA goes back to inputs, and the processor runs its reset
    /// sequence: 2 dummy reads, 3 stack cycles and the 2 reads of the vector at $FFFC.
    /// That is 7 cycles, as on a real 6502; the next tick fetches the first opcode.
    /// The core itself keeps the stack cycles of a reset from writing.
    /// </summary>
    public void Reset()
    {
        Via.Reset();
        Clock(reset: true, allowWrite: true);      // RST0, with reset held
        for (int i = 0; i < 6; i++)                // RST1, BRK0, BRK1, BRK2, BRK3, JMP0
            Clock(reset: false, allowWrite: true);
    }

    /// <summary>One clock: one cycle of the processor and the bus.</summary>
    public void Tick() => Clock(reset: false, allowWrite: true);

    /// <summary>Runs exactly this many clock cycles.</summary>
    public void Run(long cycles)
    {
        for (long i = 0; i < cycles; i++)
            Tick();
    }

    /// <summary>
    /// Runs until the processor has decoded the next instruction. The instructions before it
    /// are then finished (the core writes the last register and flags while it decodes the
    /// next opcode), and the new one has not changed anything yet except PC.
    /// <see cref="InstructionAddress"/> tells where it is. Returns the cycles used.
    /// </summary>
    public int StepInstruction()
    {
        int cycles = 0;
        bool decoded;
        do
        {
            decoded = Cpu.State == State.DECODE;
            Tick();
            cycles++;
        }
        while (!decoded);
        return cycles;
    }

    // ---- The address decoder: three gates on Ben's board.                    AAA
    //                                                                          111
    //                                                                          543
    public static bool RamSelected(ushort a) => (a & 0xC000) == 0x0000;  // a & 1100_0000 = 0000_0000   00X => $3FFF - $0000
    public static bool ViaSelected(ushort a) => (a & 0xE000) == 0x6000;  // a & 1110_0000 = 0110_0000   011 => $7FFF - $6000
    public static bool RomSelected(ushort a) => (a & 0x8000) == 0x8000;  // a & 1000_0000 = 1000_0000   100 => $FFFF - $8000

    /// <summary>What a read would give, with no side effects: for disassemblers,
    /// debuggers and tests.</summary>
    public byte Peek(ushort address)
    {
        if (RamSelected(address)) return _ram[address & 0x3FFF];  // 0011_1111 1111_1111
        if (ViaSelected(address)) return Via.Peek(address);       // The Via only uses the low 4 bits of the address (0-15)
        if (RomSelected(address)) return _rom[address & 0x7FFF];
        return 0x00;   // nothing there
    }

    // ---- One cycle: the core's clock edge, then the bus access it asked for.
    private void Clock(bool reset, bool allowWrite)
    {
        if (!reset && Cpu.State == State.DECODE)
            InstructionAddress = (ushort)(Cpu.PC - 1);   // in DECODE, PC is one past the opcode

        Cpu.Tick(_dataIn, irq: Via.Irq, nmi: false, rdy: true, reset: reset);   // NMI is tied high on Ben's board

        ushort address = Cpu.AB;
        if (Cpu.WE)
        {
            if (allowWrite) Write(address, Cpu.DO);
            _dataIn = Cpu.DO;   // the processor drives the bus: DI sees what it wrote
        }
        else
        {
            _dataIn = ViaSelected(address) ? Via.Read(address) : Peek(address);
        }

        Cycles++;
        EndCycle();
    }

    private void Write(ushort address, byte value)
    {
        if (RamSelected(address)) _ram[address & 0x3FFF] = value;
        else if (ViaSelected(address)) Via.Write(address, value);
        // A write to the ROM does nothing: its /WE is tied high.
    }

    private void EndCycle()
    {
        Via.Clock();
        Lcd.Step();
        // While the LCD is being read, the busy flag it shows can change with time.
        if (Lcd.DataOut is not null) ConnectLcd();
    }

    // The wires between the VIA's ports and the LCD, both ways.
    private void ConnectLcd()
    {
        var (rs, rw, e, data) = Wiring.ToLcd(Via.PinsA, Via.PinsB);
        Lcd.Update(rs, rw, e, data);

        // While the LCD drives its data pins, it sets the port's input pins.
        // When it lets go, nothing drives them and they read 1.
        byte mask = Wiring.DataMask;
        byte bits = Lcd.DataOut is byte lcdData ? Wiring.FromLcd(lcdData).value : mask;

        if (Wiring.DataOnPortB)
            Via.InputB = (byte)((Via.InputB & ~mask) | (bits & mask));
        else
            Via.InputA = (byte)((Via.InputA & ~mask) | (bits & mask));
    }
}
