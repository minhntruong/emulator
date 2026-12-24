using Minh6502_Core;

namespace Minh6502_01;

// Just enough to implement a CPU that resets and runs the NOP operation
// The bus will always has 0xEA (NOP) on the data pins
public class Cpu : ICpu
{
    private const ushort ResetVector = 0xFFFC;

    // What the CPU does in the coming clock cycle
    private enum State
    {
        Fetch,   // read the opcode
        Implied, // run an instruction that has no operand

        // The 7 cycles of a reset
        ResetFetch,       // read an opcode and ignore it
        ResetOperand,     // read the byte again and ignore it
        ResetStackHigh,   // where an interrupt would push PC and the status register.
        ResetStackLow,    // A reset reads instead of writing, so only S changes
        ResetStackStatus,
        ResetVectorLow,   // read the new PC
        ResetVectorHigh,
    }

    private State _state = State.Fetch;
    private byte _vectorLow; // kept until the high byte arrives

    public IPins Pins { get; } = new Pins();

    public ushort PC { get; private set; }

    // The stack pointer. The stack is at $0100-$01FF.
    public byte S { get; private set; }

    // The interrupt disable flag
    public bool I { get; private set; }

    // Abandons the current instruction. The next 7 calls to Tick carry out the reset.
    public void Reset() => _state = State.ResetFetch;

    // Runs one clock cycle, which is one bus read. NOP takes two, a reset seven.
    public void Tick()
    {
        Pins.Address = AddressOut();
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

            case State.ResetFetch:
                _state = State.ResetOperand;
                break;

            case State.ResetOperand:
                _state = State.ResetStackHigh;
                break;

            case State.ResetStackHigh:
                S--;
                _state = State.ResetStackLow;
                break;

            case State.ResetStackLow:
                S--;
                _state = State.ResetStackStatus;
                break;

            case State.ResetStackStatus:
                S--;
                _state = State.ResetVectorLow;
                break;

            case State.ResetVectorLow:
                I = true;
                _vectorLow = data;
                _state = State.ResetVectorHigh;
                break;

            case State.ResetVectorHigh:
                PC = (ushort)(data << 8 | _vectorLow);
                _state = State.Fetch;
                break;
        }
    }

    // The address the current state reads from
    private ushort AddressOut() => _state switch
    {
        State.ResetStackHigh or State.ResetStackLow or State.ResetStackStatus => (ushort)(0x0100 | S),
        State.ResetVectorLow => ResetVector,
        State.ResetVectorHigh => ResetVector + 1,
        _ => PC,
    };

    // The state that follows the fetch of this opcode
    private static State Decode(byte opcode) => opcode switch
    {
        0xEA => State.Implied, // NOP
        _ => throw new NotImplementedException($"Opcode ${opcode:X2}"),
    };
}

public class Pins : IPins
{
    public ushort Address { get; set; }

    // Nothing is connected yet, so every read returns NOP
    public byte Data => 0xEA;
}
