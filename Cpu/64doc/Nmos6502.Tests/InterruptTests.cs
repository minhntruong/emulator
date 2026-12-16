namespace Nmos6502.Tests;

[TestClass]
public sealed class InterruptTests
{
    private static Machine WithVectors(params byte[] program)
    {
        var m = new Machine(0x0200, program);
        m[0xFFFA] = 0x00; m[0xFFFB] = 0x90; // NMI -> $9000
        m[0xFFFE] = 0x00; m[0xFFFF] = 0xA0; // IRQ/BRK -> $A000
        m[0x9000] = 0xEA; m[0x9001] = 0xEA;
        m[0xA000] = 0xEA;
        return m;
    }

    [TestMethod]
    public void IrqIsTakenAfterTheCurrentInstructionAndPushesBClear()
    {
        var m = WithVectors(0xEA, 0xEA);
        m.Cpu.I = false;
        m.Cpu.IrqLine = true;
        m.Cpu.Step(); // NOP finishes
        Assert.AreEqual(0x0201, m.Cpu.PC);
        Assert.AreEqual(7, m.Cpu.Step()); // interrupt sequence
        Assert.AreEqual(0xA000, m.Cpu.PC);
        Assert.AreEqual(0x02, m[0x01FD]);
        Assert.AreEqual(0x01, m[0x01FC]);
        Assert.AreEqual(0, m[0x01FB] & 0x10, "B must be clear for a hardware interrupt");
        Assert.IsTrue(m.Cpu.I);
    }

    [TestMethod]
    public void IrqIsIgnoredWhileIIsSet()
    {
        var m = WithVectors(0xEA, 0xEA);
        m.Cpu.I = true;
        m.Cpu.IrqLine = true;
        m.Cpu.Step();
        m.Cpu.Step();
        Assert.AreEqual(0x0202, m.Cpu.PC);
    }

    [TestMethod]
    public void CliLetsOneMoreInstructionRunBeforeIrq()
    {
        var m = WithVectors(0x58, 0xEA, 0xEA); // CLI ; NOP ; NOP
        m.Cpu.I = true;
        m.Cpu.IrqLine = true;
        m.Cpu.Step(); // CLI: the poll in its last cycle still saw I set
        m.Cpu.Step(); // NOP runs
        Assert.AreEqual(0x0202, m.Cpu.PC);
        m.Cpu.Step();
        Assert.AreEqual(0xA000, m.Cpu.PC);
    }

    [TestMethod]
    public void SeiStillTakesAPendingIrq()
    {
        var m = WithVectors(0x78, 0xEA); // SEI ; NOP
        m.Cpu.I = false;
        m.Cpu.IrqLine = true;
        m.Cpu.Step();
        m.Cpu.Step();
        Assert.AreEqual(0xA000, m.Cpu.PC);
    }

    [TestMethod]
    public void NmiIsEdgeTriggered()
    {
        var m = WithVectors(0xEA, 0xEA, 0xEA);
        m.Cpu.NmiLine = true;
        m.Cpu.Step();
        m.Cpu.Step();
        Assert.AreEqual(0x9000, m.Cpu.PC);
        m.Cpu.Step(); // handler's NOP; the line is still held low, but there is no new edge
        Assert.AreEqual(0x9001, m.Cpu.PC);
        m.Cpu.Step();
        Assert.AreEqual(0x9002, m.Cpu.PC);
    }

    [TestMethod]
    public void NmiHijacksBrk()
    {
        var m = WithVectors(0x00, 0x00);
        m.Cpu.I = true;
        // Raise NMI during BRK's third cycle, before the vector fetch.
        var bus = new TriggerBus(m.Ram, m.Cpu, cycle: 3);
        var cpu = new Cpu(bus) { PC = 0x0200, S = 0xFD };
        bus.Target = cpu;
        cpu.Step();
        Assert.AreEqual(0x9000, cpu.PC);
        Assert.AreNotEqual(0, m[0x01FB] & 0x10, "B stays set in the pushed P");
    }

    [TestMethod]
    public void TakenBranchWithoutPageCrossDelaysInterrupt()
    {
        // The IRQ arrives during the branch's second cycle. A taken branch that does not cross
        // a page skips the poll in its last cycle, so the next instruction runs first.
        var m = WithVectors(0xD0, 0x00, 0xEA, 0xEA); // BNE +0 ; NOP ; NOP
        var bus = new TriggerBus(m.Ram, null, cycle: 2, irq: true);
        var cpu = new Cpu(bus) { PC = 0x0200, S = 0xFD, Z = false, I = false };
        bus.Target = cpu;
        cpu.Step(); // branch
        cpu.Step(); // NOP
        Assert.AreEqual(0x0203, cpu.PC);
        cpu.Step();
        Assert.AreEqual(0xA000, cpu.PC);
    }

    /// <summary>Asserts NMI (or IRQ) during a given bus cycle.</summary>
    private sealed class TriggerBus(Ram ram, Cpu? target, int cycle, bool irq = false) : IBus
    {
        private int _count;
        public Cpu? Target { get; set; } = target;

        private void Tick()
        {
            if (++_count != cycle || Target is null) return;
            if (irq) Target.IrqLine = true; else Target.NmiLine = true;
        }

        public byte Read(ushort address) { Tick(); return ram.Read(address); }
        public void Write(ushort address, byte value) { Tick(); ram.Write(address, value); }
    }
}
