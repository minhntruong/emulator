using Arlet.Cpu6502;

namespace BenEater.Tests;

/// <summary>Interrupt behaviour that every 6502 shares, NMOS or CMOS. cpu.v gets these wrong.</summary>
[TestClass]
public class ArletInterruptTests
{
    private const ushort Program = 0x8000, IrqHandler = 0x9000, NmiHandler = 0xA000;
    private const byte Nop = 0xEA, Brk = 0x00, Cli = 0x58, Sei = 0x78, Plp = 0x28, Pha = 0x48, Rti = 0x40, LdaImm = 0xA9;

    /// <summary>A CPU with 64 KB of memory full of NOPs, the three vectors, and a log of the writes.</summary>
    private sealed class Machine
    {
        public Cpu Cpu { get; } = new();
        public byte[] Memory { get; } = new byte[0x10000];
        public List<byte> Pushed { get; } = new();
        public List<ushort> Reads { get; } = new();
        public bool Irq, Nmi, Rdy = true;
        private byte _di;

        public Machine(params byte[] program)
        {
            Array.Fill(Memory, Nop);
            SetVector(0xFFFA, NmiHandler);
            SetVector(0xFFFC, Program);
            SetVector(0xFFFE, IrqHandler);
            program.CopyTo(Memory, Program);

            Tick(reset: true);
            Run(6);
            Reads.Clear();
        }

        private void SetVector(int at, ushort target)
        {
            Memory[at] = (byte)target;
            Memory[at + 1] = (byte)(target >> 8);
        }

        public void Tick(bool reset = false)
        {
            Cpu.Tick(_di, Irq, Nmi, Rdy, reset);
            if (!Rdy) return;   // stalled: no bus access
            if (Cpu.WE)
            {
                Memory[Cpu.AB] = _di = Cpu.DO;
                Pushed.Add(Cpu.DO);
            }
            else
            {
                _di = Memory[Cpu.AB];
                Reads.Add(Cpu.AB);
            }
        }

        public void Run(int cycles)
        {
            for (int i = 0; i < cycles; i++) Tick();
        }

        /// <summary>Runs up to and including the push of the first interrupt or BRK. Returns the pushed PC and P.</summary>
        public (int PC, byte P) RunToInterrupt()
        {
            Pushed.Clear();
            for (int i = 0; i < 100 && Pushed.Count < 3; i++) Tick();
            Assert.HasCount(3, Pushed, "no interrupt was taken");
            return (Pushed[0] << 8 | Pushed[1], Pushed[2]);
        }
    }

    // ---- 1. An NMI is never lost

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Nmi_IsTakenExactlyOnce_WheneverItArrives(bool duringIrq)
    {
        for (int arrival = 0; arrival < 30; arrival++)
        {
            // BRK, or CLI with the IRQ line active until its handler starts
            var m = new Machine(Nop, duringIrq ? Cli : Brk);
            m.Memory[IrqHandler + 2] = Rti;
            m.Memory[NmiHandler + 2] = Rti;
            m.Irq = duringIrq;

            for (int cycle = 0; cycle < 80; cycle++)
            {
                m.Nmi = cycle >= arrival;   // one edge, then held
                m.Tick();
                if (m.Cpu.AB == IrqHandler || m.Cpu.AB == NmiHandler) m.Irq = false;
            }

            int vectorReads = m.Reads.Count(a => a == 0xFFFA);
            Assert.AreEqual(1, vectorReads, $"NMI arriving at cycle {arrival}, during {(duringIrq ? "an IRQ" : "BRK")}");
            Assert.AreEqual((byte)0xFD, m.Cpu.S, $"the stack is balanced, NMI at cycle {arrival}");
        }
    }

    [TestMethod]
    public void Nmi_PendingWhenResetStarts_IsDiscarded()
    {
        var m = new Machine();
        m.Nmi = true;
        m.Tick();
        m.Tick(reset: true);
        m.Reads.Clear();
        m.Run(40);
        CollectionAssert.DoesNotContain(m.Reads, (ushort)0xFFFA);
    }

    // ---- 2. B tells BRK from an interrupt, whatever the lines do

    [TestMethod]
    public void Brk_PushesB_EvenWithTheIrqLineActive()
    {
        var m = new Machine(Nop, Brk) { Irq = true };   // I is set by the reset: the IRQ is masked
        var (pc, p) = m.RunToInterrupt();
        Assert.AreEqual(Program + 3, pc);
        Assert.AreEqual(0x10, p & 0x10);
    }

    [TestMethod]
    public void Irq_PushesBClear_EvenIfTheLineIsReleasedDuringTheSequence()
    {
        var m = new Machine(Cli) { Irq = true };
        m.Pushed.Clear();
        while (m.Pushed.Count == 0) m.Tick();
        m.Irq = false;
        m.Run(2);
        Assert.AreEqual(0, m.Pushed[2] & 0x10);
    }

    [TestMethod]
    public void Nmi_PushesBClear()
    {
        var m = new Machine { Nmi = true };
        Assert.AreEqual(0, m.RunToInterrupt().P & 0x10);
    }

    // ---- 3. CLI, SEI and PLP change I too late for the IRQ poll of their own last cycle; RTI does not

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Cli_LetsOneMoreInstructionRun(bool stalls)
    {
        var m = new Machine(Nop, Cli, Nop, Nop) { Irq = true };
        Assert.AreEqual(Program + 3, RunToInterrupt(m, stalls).PC);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Sei_DoesNotStopAnIrqThatIsAlreadyWaiting(bool stalls)
    {
        var m = new Machine(Cli, Sei, Nop, Nop) { Irq = true };
        var (pc, p) = RunToInterrupt(m, stalls);
        Assert.AreEqual(Program + 2, pc, "taken after SEI");
        Assert.AreEqual(0x04, p & 0x04, "with I already set in the pushed P");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Plp_LetsOneMoreInstructionRun(bool stalls)
    {
        var m = new Machine(LdaImm, 0x00, Pha, Plp, Nop, Nop);
        while (m.Pushed.Count == 0) m.Tick();   // the PHA
        m.Irq = true;
        Assert.AreEqual(Program + 5, RunToInterrupt(m, stalls).PC);
    }

    [TestMethod]
    public void Rti_RestoresIInTimeForTheNextPoll()
    {
        // BRK with I clear; the handler asserts the line (masked there) and returns
        var m = new Machine(Cli, Brk, Nop, Nop, Nop);
        m.Memory[IrqHandler] = Rti;
        m.RunToInterrupt();
        m.Irq = true;
        Assert.AreEqual(Program + 3, m.RunToInterrupt().PC, "right after RTI, before any other instruction");
    }

    // ---- BRK and decimal mode: the byte after BRK is not an instruction

    [TestMethod]
    [DataRow(0x69)]   // ADC
    [DataRow(0xE9)]   // SBC
    public void Brk_InDecimalMode_IgnoresTheByteAfterIt(int signature)
    {
        var m = new Machine(0xF8, Brk, (byte)signature);   // SED; BRK
        m.Run(16);
        Assert.AreEqual((byte)0xFA, m.Cpu.S);
    }

    /// <summary>With stalls, every cycle is first held once with RDY low: nothing may change.</summary>
    private static (int PC, byte P) RunToInterrupt(Machine m, bool stalls)
    {
        if (!stalls) return m.RunToInterrupt();
        m.Pushed.Clear();
        for (int i = 0; i < 100 && m.Pushed.Count < 3; i++)
        {
            m.Rdy = false;
            m.Tick();
            m.Rdy = true;
            m.Tick();
        }
        Assert.HasCount(3, m.Pushed, "no interrupt was taken");
        return (m.Pushed[0] << 8 | m.Pushed[1], m.Pushed[2]);
    }
}
