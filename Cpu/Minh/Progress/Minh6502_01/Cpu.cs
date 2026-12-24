using Minh6502_Core;

namespace Minh6502_00;

public class Cpu : ICpu
{
    private const ushort ResetVector = 0xFFFC;

    public IPins Pins { get; } = new Pins();

    private ushort PC { get; set; }

    // The stack pointer
    private byte S { get; set; }

    // The interrupt disable flag
    private bool I { get; set; }

    private State _state = State.Fetch;

    public void Reset() => ResetSimplified();

    // Applies the result of a reset at once, without the 7 cycles the real chip takes. The next
    // Tick fetches the first instruction.
    private void ResetSimplified()
    {
        PC = (ushort)(Read(ResetVector) | Read(ResetVector + 1) << 8);
        S = 0xFD;
        I = true;
        _state = State.Fetch;
    }

    private byte Read(ushort address)
    {
        Pins.Address = address;
        return Pins.Data;
    }

    public void Tick()
    {
        Pins.Address = PC;
        byte data = Pins.Data;

        switch (_state)
        {
            case State.Fetch:
                PC++;
                _state = Decode(data);
                break;
            case State.Implied:
                // The byte read is ignored and PC stays put. NOP has nothing else to do.
                _state = State.Fetch;
                break;
        }
    }

    private enum State
    {
        Fetch,
        Implied
    }

    private static State Decode(byte opcode) => opcode switch
    {
        0xEA => State.Implied, // NOP
        _ => throw new NotImplementedException($"Opcode {opcode:X2} not implemented.")
    };
}

public class Pins : IPins
{
    public ushort Address { get; set; }
    public byte Data => 0xEA; // NOP
}