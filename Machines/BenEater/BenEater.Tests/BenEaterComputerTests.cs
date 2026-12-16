namespace BenEater.Tests;

// The whole of Ben Eater's computer: the Arlet 6502 core, RAM, VIA, LCD and ROM.
[TestClass]
public class BenEaterComputerTests
{
    private const ushort PORTB = BenEaterRoms.PORTB, PORTA = BenEaterRoms.PORTA;
    private const ushort DDRB = BenEaterRoms.DDRB, DDRA = BenEaterRoms.DDRA;
    private const byte E = BenEaterRoms.E, RW = BenEaterRoms.RW, RS = BenEaterRoms.RS;

    [TestMethod]
    public void HelloWorld_ShowsOnTheLcd()
    {
        var computer = new BenEaterComputer(BenEaterRoms.HelloWorld());
        computer.Run(100_000);   // 0.1 s at 1 MHz
        Assert.AreEqual("Hello, world!   ", computer.Lcd.Line(0));
        Assert.IsTrue(computer.Lcd.CursorOn);
    }

    [TestMethod]
    public void HelloWorld_WaitsForTheBusyFlag()
    {
        // The clear command takes 1.52 ms. lcd_wait must hold the first
        // character back until then; without it the LCD would drop it.
        var computer = new BenEaterComputer(BenEaterRoms.HelloWorld());
        int Characters() => computer.Lcd.Log.Count(entry => entry.isData);

        computer.Run(1_000);
        Assert.AreEqual(0, Characters(), "still clearing: no character yet");
        Assert.IsTrue(computer.Lcd.Busy);
        computer.Run(100_000);
        Assert.AreEqual(13, Characters());
    }

    [TestMethod]
    public void Reset_StartsAtTheVector()
    {
        var a = new FluentAssembler.Assembler(0x8000).Org(0x9000);
        a.Label("start");
        a.Jmp("start");
        a.Vectors(reset: "start");
        var computer = new BenEaterComputer(a.Build());
        Assert.AreEqual(7, computer.Cycles, "the reset sequence is 7 cycles");
        computer.Tick();
        Assert.IsFalse(computer.Cpu.WE);
        Assert.AreEqual(0x9000, computer.Cpu.AB, "cycle 8 fetches the first opcode, from the vector");
    }

    [TestMethod]
    public void Rom_MustBe32K()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new BenEaterComputer(new byte[16384]));
    }

    [TestMethod]
    [DataRow(0x0000, true, false, false)]
    [DataRow(0x3FFF, true, false, false)]
    [DataRow(0x4000, false, false, false)]
    [DataRow(0x5000, false, false, false)]
    [DataRow(0x6000, false, true, false)]
    [DataRow(0x7FFF, false, true, false)]
    [DataRow(0x8000, false, false, true)]
    [DataRow(0xFFFF, false, false, true)]
    public void AddressDecoding(int address, bool ram, bool via, bool rom)
    {
        Assert.AreEqual(ram, BenEaterComputer.RamSelected((ushort)address));
        Assert.AreEqual(via, BenEaterComputer.ViaSelected((ushort)address));
        Assert.AreEqual(rom, BenEaterComputer.RomSelected((ushort)address));
    }

    [TestMethod]
    public void RamAndRom_FromTheProcessor()
    {
        var a = new FluentAssembler.Assembler();
        a.Label("reset");
        a.LdaImm(0x42); a.Sta(0x3FFF);     // RAM, last byte
        a.LdaImm(0x99); a.Sta(0x4000);     // nothing there
        a.LdaImm(0x55); a.Sta(0x8000);     // ROM: ignored
        a.Label("loop"); a.Jmp("loop");
        a.Vectors(reset: "reset");

        var computer = new BenEaterComputer(a.Build());
        computer.Run(100);
        Assert.AreEqual(0x42, computer.Peek(0x3FFF));
        Assert.AreEqual(0x00, computer.Peek(0x4000));
        Assert.AreEqual(0xA9, computer.Peek(0x8000), "the ROM keeps its first opcode");
    }

    [TestMethod]
    public void FourBitWiring_HelloOnPortB()
    {
        // 4-bit wiring: DB4-DB7 = PB0-PB3, RS = PB4, RW = PB5, E = PB6.
        // No busy-flag check here, so let the LCD be instant.
        const byte rs = 0x10, e = 0x40;
        var a = new FluentAssembler.Assembler();
        a.Label("reset");
        a.LdaImm(0xFF); a.Sta(DDRB);

        void Half(byte nibble, byte control)
        {
            a.LdaImm((byte)(nibble | control)); a.Sta(PORTB);
            a.LdaImm((byte)(nibble | control | e)); a.Sta(PORTB);
            a.LdaImm((byte)(nibble | control)); a.Sta(PORTB);
        }
        void Byte(byte b, byte control) { Half((byte)(b >> 4), control); Half((byte)(b & 0x0F), control); }

        Half(0x2, 0);                          // still 8-bit: "go to 4-bit", one half
        Byte(0x28, 0);                         // 4-bit, 2 lines, 5x8
        Byte(0x0E, 0);
        Byte(0x06, 0);
        Byte(0x01, 0);
        foreach (char c in "nibbles") Byte((byte)c, rs);
        a.Label("loop"); a.Jmp("loop");
        a.Vectors(reset: "reset");

        var computer = new BenEaterComputer(a.Build(), LcdWiring.FourBitPortB);
        computer.Lcd.SimulateBusy = false;
        computer.Run(3000);
        Assert.AreEqual("nibbles         ", computer.Lcd.Line(0));
    }

    [TestMethod]
    public void Button_InterruptsTheProcessor_AndTheHandlerCounts()
    {
        var computer = new BenEaterComputer(BenEaterRoms.ButtonCounter());
        computer.Run(100);
        Assert.AreEqual(0, computer.Peek(0x0200));

        for (int press = 1; press <= 3; press++)
        {
            computer.Button = true;
            computer.Run(1_000);
            computer.Button = false;
            computer.Run(1_000);
            Assert.AreEqual(press, computer.Peek(0x0200), $"press {press}");
            Assert.IsFalse(computer.Via.Irq, "the handler cleared the flag");
        }
    }

    [TestMethod]
    public void Timer1_FreeRunning_InterruptsAtItsRate()
    {
        // T1 free-running every 10,000 cycles (latch 9,998), as in Ben's timer
        // video. The handler counts at $0200.
        var a = new FluentAssembler.Assembler();
        a.Label("reset");
        a.LdxImm(0xFF); a.Txs();
        a.LdaImm(0); a.Sta(0x0200);
        a.LdaImm(0x40); a.Sta(0x600B);           // ACR: T1 free-running
        a.LdaImm(0x0E); a.Sta(0x6004);           // T1C-L = $0E
        a.LdaImm(0x27); a.Sta(0x6005);           // T1C-H = $27: start ($270E = 9,998)
        a.LdaImm(0xC0); a.Sta(0x600E);           // IER: enable T1
        a.Cli();
        a.Label("loop"); a.Jmp("loop");
        a.Label("irq");
        a.Bit(0x6004);                           // reading T1C-L clears the flag
        a.Inc(0x0200);
        a.Rti();
        a.Vectors(reset: "reset", irq: "irq", nmi: "irq");

        var computer = new BenEaterComputer(a.Build());
        computer.Run(101_000);                   // a little over 0.1 s: ten interrupts
        Assert.AreEqual(10, computer.Peek(0x0200));
    }
}
