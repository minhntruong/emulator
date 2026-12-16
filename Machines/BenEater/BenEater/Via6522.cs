namespace BenEater;

// The W65C22 VIA (Versatile Interface Adapter) of Ben Eater's computer.
//
// What it has here: the two 8-bit ports with their direction registers, Timer 1
// (one-shot and free-running), the CA1 interrupt input, and the interrupt
// registers (IFR, IER) that drive the IRQ line. Ben's videos use exactly these.
// Not here yet: Timer 2, the shift register, CA2/CB1/CB2 and handshaking, and
// PB7 output from Timer 1. Their registers read as zero and ignore writes,
// except PCR and ACR, which are kept so a program can read back what it wrote.
//
// Timing: the processor makes one bus access per cycle. The computer calls
// Read or Write when that access is for the VIA, then Clock() once for every
// cycle, whoever it was for. Timer 1 counts in Clock().
public sealed class Via6522
{
    // Register numbers: the low four address bits (RS0-RS3).
    public const int ORB = 0x0, ORA = 0x1, DDRB = 0x2, DDRA = 0x3;
    public const int T1CL = 0x4, T1CH = 0x5, T1LL = 0x6, T1LH = 0x7;
    public const int T2CL = 0x8, T2CH = 0x9, SR = 0xA, ACR = 0xB, PCR = 0xC;
    public const int IFR = 0xD, IER = 0xE, ORA_NH = 0xF;

    // Interrupt flag bits (IFR and IER)
    public const byte IrqCa2 = 0x01, IrqCa1 = 0x02, IrqShift = 0x04, IrqCb2 = 0x08,
                      IrqCb1 = 0x10, IrqT2 = 0x20, IrqT1 = 0x40;

    // ---- Registers a program knows about
    public byte OutputB { get; private set; }
    public byte OutputA { get; private set; }
    public byte DirectionB { get; private set; }   // 1 = output
    public byte DirectionA { get; private set; }
    public byte AuxControl { get; private set; }
    public byte PeripheralControl { get; private set; }
    public byte InterruptFlags { get; private set; }   // bits 0-6; bit 7 is computed
    public byte InterruptEnable { get; private set; }  // bits 0-6

    // ---- Timer 1
    public ushort Timer1Counter { get; private set; }
    public ushort Timer1Latch { get; private set; }
    private bool _t1Armed;          // one-shot: may it still raise its flag?
    private bool _t1Reload;         // free-run: the latch goes in on the next cycle
    private bool _t1JustWritten;    // the counter does not count in the cycle it was loaded

    // ---- What the outside world puts on the pins.
    // A bit is 1 when nothing drives that pin low: an input with nothing on it reads 1.
    public byte InputA { get; set; } = 0xFF;
    public byte InputB { get; set; } = 0xFF;

    /// <summary>The CA1 pin. Ben's button pulls it low when pressed.</summary>
    public bool Ca1 { get; set; } = true;
    private bool _ca1Before = true;

    /// <summary>Raised after a write that may have changed the output pins,
    /// so the devices on them can look.</summary>
    public event Action? PinsChanged;

    // ---- The pins as the outside world sees them: where a pin is an output,
    // the register; where it is an input, whatever drives it.
    public byte PinsA => (byte)((OutputA & DirectionA) | (InputA & ~DirectionA));
    public byte PinsB => (byte)((OutputB & DirectionB) | (InputB & ~DirectionB));

    /// <summary>The IRQ pin, active when true (the real pin is active low).</summary>
    public bool Irq => (InterruptFlags & InterruptEnable & 0x7F) != 0;

    /// <summary>What a read of a register gives, without changing anything.</summary>
    public byte Peek(int register) => (register & 0x0F) switch
    {
        ORB => PinsB,
        ORA or ORA_NH => PinsA,
        DDRB => DirectionB,
        DDRA => DirectionA,
        T1CL => (byte)Timer1Counter,
        T1CH => (byte)(Timer1Counter >> 8),
        T1LL => (byte)Timer1Latch,
        T1LH => (byte)(Timer1Latch >> 8),
        ACR => AuxControl,
        PCR => PeripheralControl,
        IFR => (byte)(InterruptFlags | (Irq ? 0x80 : 0x00)),
        IER => (byte)(InterruptEnable | 0x80),
        _ => 0x00,   // Timer 2 and the shift register: not built
    };

    /// <summary>A read by the processor: the value, and its side effects.</summary>
    public byte Read(int register)
    {
        register &= 0x0F;
        byte value = Peek(register);
        switch (register)
        {
            case ORA: ClearFlags(IrqCa1 | IrqCa2); break;  // ORA_NH ($F) leaves them
            case T1CL: ClearFlags(IrqT1); break;
        }
        return value;
    }

    /// <summary>A write by the processor.</summary>
    public void Write(int register, byte value)
    {
        switch (register & 0x0F)
        {
            case ORB: OutputB = value; break;
            case ORA: OutputA = value; ClearFlags(IrqCa1 | IrqCa2); break;
            case ORA_NH: OutputA = value; break;
            case DDRB: DirectionB = value; break;
            case DDRA: DirectionA = value; break;

            case T1CL:
            case T1LL:
                Timer1Latch = (ushort)((Timer1Latch & 0xFF00) | value);
                break;
            case T1CH:
                // Writing the high byte starts the timer: latch into counter, flag down.
                Timer1Latch = (ushort)((value << 8) | (Timer1Latch & 0x00FF));
                Timer1Counter = Timer1Latch;
                ClearFlags(IrqT1);
                _t1Armed = true;
                _t1Reload = false;
                _t1JustWritten = true;
                break;
            case T1LH:
                Timer1Latch = (ushort)((value << 8) | (Timer1Latch & 0x00FF));
                ClearFlags(IrqT1);   // the W65C22 clears the flag here too
                break;

            case ACR: AuxControl = value; break;
            case PCR: PeripheralControl = value; break;

            case IFR:
                // Writing a 1 clears that flag.
                ClearFlags((byte)(value & 0x7F));
                break;
            case IER:
                // Bit 7 says whether the other 1 bits are set or cleared.
                if ((value & 0x80) != 0) InterruptEnable |= (byte)(value & 0x7F);
                else InterruptEnable &= (byte)~(value & 0x7F);
                break;
        }
        PinsChanged?.Invoke();
    }

    /// <summary>One cycle of phi2: Timer 1 counts and CA1 is looked at.</summary>
    public void Clock()
    {
        CountTimer1();
        WatchCa1();
    }

    private bool FreeRunning => (AuxControl & 0x40) != 0;

    // The counter goes N, N-1, ... 0, $FFFF: the flag rises when it rolls over,
    // so a free-running timer fires every N+2 cycles, as the data sheet says.
    private void CountTimer1()
    {
        if (_t1JustWritten) { _t1JustWritten = false; return; }
        if (_t1Reload)
        {
            Timer1Counter = Timer1Latch;
            _t1Reload = false;
            return;
        }

        bool rollsOver = Timer1Counter == 0;
        Timer1Counter--;
        if (!rollsOver) return;

        if (FreeRunning)
        {
            InterruptFlags |= IrqT1;
            _t1Reload = true;
        }
        else if (_t1Armed)
        {
            InterruptFlags |= IrqT1;
            _t1Armed = false;   // one-shot: once, until T1C-H is written again
        }
    }

    // PCR bit 0: 0 = CA1 flags on a falling edge, 1 = on a rising edge.
    private void WatchCa1()
    {
        bool risingWanted = (PeripheralControl & 0x01) != 0;
        bool fell = _ca1Before && !Ca1;
        bool rose = !_ca1Before && Ca1;
        if (risingWanted ? rose : fell) InterruptFlags |= IrqCa1;
        _ca1Before = Ca1;
    }

    private void ClearFlags(byte bits) => InterruptFlags &= (byte)~bits;

    /// <summary>The /RES pin: everything back to zero, all pins inputs.
    /// (The timers and latches are not cleared by a reset on the real chip.)</summary>
    public void Reset()
    {
        OutputA = OutputB = 0;
        DirectionA = DirectionB = 0;
        AuxControl = PeripheralControl = 0;
        InterruptFlags = InterruptEnable = 0;
        _t1Armed = _t1Reload = false;
        PinsChanged?.Invoke();
    }
}
