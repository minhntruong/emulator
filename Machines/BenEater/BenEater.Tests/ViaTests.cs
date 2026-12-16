namespace BenEater.Tests;

// The 65C22 VIA on its own: ports, Timer 1, CA1 and the interrupt registers.
// Each helper is one processor cycle: the access, then Clock(), as the computer does it.
[TestClass]
public class ViaTests
{
    private Via6522 _via = null!;

    [TestInitialize]
    public void Setup() => _via = new Via6522();

    private void Write(int register, byte value) { _via.Write(register, value); _via.Clock(); }
    private byte Read(int register) { byte v = _via.Read(register); _via.Clock(); return v; }
    private void Idle(int cycles = 1)
    {
        for (int i = 0; i < cycles; i++) _via.Clock();
    }

    [TestMethod]
    public void OutputPins_FollowTheRegister_OnlyWhereTheDirectionIsOutput()
    {
        _via.InputB = 0xFF;
        Write(Via6522.ORB, 0x00);
        Assert.AreEqual(0xFF, _via.PinsB, "all inputs after reset: nothing drives them, they read 1");

        Write(Via6522.DDRB, 0x0F);
        Assert.AreEqual(0xF0, _via.PinsB, "low half outputs at 0, high half inputs at 1");

        Write(Via6522.ORB, 0x55);
        Assert.AreEqual(0xF5, _via.PinsB);
        Assert.AreEqual(0xF5, Read(Via6522.ORB), "a read of port B mixes the outputs and the inputs");
    }

    [TestMethod]
    public void RegistersRepeat_EverySixteenBytes()
    {
        _via.Write(0x7FF2, 0xAB);   // $7FF2: register 2, DDRB
        Assert.AreEqual(0xAB, _via.DirectionB);
    }

    [TestMethod]
    public void Peek_HasNoSideEffects()
    {
        Write(Via6522.T1CL, 1);
        Write(Via6522.T1CH, 0);
        Idle(5);
        _via.Peek(Via6522.T1CL);
        Assert.AreNotEqual(0, _via.InterruptFlags & Via6522.IrqT1);
    }

    [TestMethod]
    public void Timer1_FreeRunning_FiresEveryNPlus2Cycles()
    {
        Write(Via6522.ACR, 0x40);              // T1 free-running
        Write(Via6522.T1CL, 10);
        Write(Via6522.T1CH, 0);                // start: N = 10

        var firedAt = new List<int>();
        for (int cycle = 1; cycle <= 40; cycle++)
        {
            Idle();
            if ((_via.InterruptFlags & Via6522.IrqT1) != 0)
            {
                firedAt.Add(cycle);
                Write(Via6522.IFR, Via6522.IrqT1);   // clear it (this is a cycle too)
                cycle++;
            }
        }

        Assert.AreEqual(11, firedAt[0], "first time: N + 1 cycles after the write");
        for (int i = 1; i < firedAt.Count; i++)
            Assert.AreEqual(12, firedAt[i] - firedAt[i - 1], "then every N + 2 cycles");
    }

    [TestMethod]
    public void Timer1_OneShot_FiresOnce()
    {
        Write(Via6522.T1CL, 5);
        Write(Via6522.T1CH, 0);
        int fired = 0;
        for (int i = 0; i < 100; i++)
        {
            Idle();
            if ((_via.InterruptFlags & Via6522.IrqT1) != 0) { fired++; Read(Via6522.T1CL); }
        }
        Assert.AreEqual(1, fired);
    }

    [TestMethod]
    public void ReadingT1CL_ClearsTheTimerFlag()
    {
        Write(Via6522.T1CL, 1);
        Write(Via6522.T1CH, 0);
        Idle(5);
        Assert.AreNotEqual(0, _via.InterruptFlags & Via6522.IrqT1);
        Read(Via6522.T1CL);
        Assert.AreEqual(0, _via.InterruptFlags & Via6522.IrqT1);
    }

    [TestMethod]
    public void Irq_OnlyWhenAFlagIsUpAndEnabled()
    {
        Write(Via6522.T1CL, 1);
        Write(Via6522.T1CH, 0);
        Idle(5);
        Assert.IsFalse(_via.Irq, "flag up but not enabled");
        Assert.AreEqual(Via6522.IrqT1, Read(Via6522.IFR), "IFR bit 7 stays low without IRQ");

        Write(Via6522.IER, 0x80 | Via6522.IrqT1);  // bit 7 = 1: enable
        Assert.IsTrue(_via.Irq);
        Assert.AreEqual(0x80 | Via6522.IrqT1, Read(Via6522.IFR));
        Assert.AreEqual(0x80 | Via6522.IrqT1, Read(Via6522.IER), "IER reads with bit 7 set");

        Write(Via6522.IER, Via6522.IrqT1);         // bit 7 = 0: disable
        Assert.IsFalse(_via.Irq);
    }

    [TestMethod]
    public void Ca1_FallingEdge_SetsTheFlag_ReadingOraClearsIt()
    {
        Write(Via6522.PCR, 0x00);              // CA1: falling edge
        Write(Via6522.IER, 0x80 | Via6522.IrqCa1);

        _via.Ca1 = false;                      // the button goes down
        Idle();
        Assert.IsTrue(_via.Irq);

        Read(Via6522.ORA_NH);
        Assert.IsTrue(_via.Irq, "register $F reads port A without clearing CA1");

        Read(Via6522.ORA);
        Assert.IsFalse(_via.Irq, "register $1 clears it");

        _via.Ca1 = true;                       // let go: a rising edge, not wanted
        Idle();
        Assert.IsFalse(_via.Irq);
    }

    [TestMethod]
    public void Ca1_RisingEdge_WhenPcrSaysSo()
    {
        Write(Via6522.PCR, 0x01);
        _via.Ca1 = false; Idle();
        Assert.AreEqual(0, _via.InterruptFlags & Via6522.IrqCa1);
        _via.Ca1 = true; Idle();
        Assert.AreNotEqual(0, _via.InterruptFlags & Via6522.IrqCa1);
    }
}
