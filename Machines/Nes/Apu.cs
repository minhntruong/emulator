namespace Nes;

public sealed class Apu
{
    public bool IrqPending { get; set; }

    // ---- DMC: only the parts that move sample bytes ------------------------
    // The memory reader (address, bytes remaining, sample buffer) and the part of the output
    // unit that empties the buffer into its shift register. Not here yet: the output level
    // ($4011 and the delta steps) and the end-of-sample IRQ.

    // Timer periods in CPU cycles for the 16 rate indexes (NTSC)
    private static readonly ushort[] DmcPeriods =
        [428, 380, 340, 320, 286, 254, 226, 214, 190, 160, 142, 128, 106, 84, 72, 54];

    private int _dmcRate;            // $4010 bits 0-3
    private bool _dmcLoop;           // $4010 bit 6
    private byte _dmcAddressLoad;    // $4012
    private byte _dmcLengthLoad;     // $4013
    private int _dmcBytesRemaining;
    private byte _dmcSampleBuffer;
    private bool _dmcBufferFull;
    private int _dmcTimer;
    private int _dmcBitsRemaining = 8;
    private byte _dmcShifter;        // the byte being played

    // The address of the next sample byte
    public ushort DmcAddress { get; private set; } = 0xC000;

    // The sample buffer is empty and bytes remain: the DMC DMA should fetch a byte
    public bool DmcNeedsSample => !_dmcBufferFull && _dmcBytesRemaining != 0;

    // The coming fetch was asked for by a $4015 write (a load DMA), not by the output unit
    public bool DmcLoadPending { get; private set; }

    public void Reset()
    {
        // Reset silences the channels, as a write of 0 to $4015
        _dmcBytesRemaining = 0;
        DmcLoadPending = false;
    }

    public void WriteRegister(ushort address, byte value)
    {
        switch (address)
        {
            case 0x4010:
                _dmcLoop = (value & 0x40) != 0;
                _dmcRate = value & 0x0F;
                break;
            case 0x4012:
                _dmcAddressLoad = value;
                break;
            case 0x4013:
                _dmcLengthLoad = value;
                break;
            case 0x4015:
                if ((value & 0x10) == 0)
                {
                    _dmcBytesRemaining = 0;
                }
                else if (_dmcBytesRemaining == 0)
                {
                    RestartDmcSample();
                    DmcLoadPending = !_dmcBufferFull;
                }
                break;
        }
    }

    // $4015 read. Only bit 4 for now: DMC bytes remain.
    public byte ReadStatus() => (byte)(_dmcBytesRemaining != 0 ? 0x10 : 0x00);

    // The DMC DMA has read a sample byte
    public void DmcFillSampleBuffer(byte value)
    {
        _dmcSampleBuffer = value;
        _dmcBufferFull = true;
        DmcLoadPending = false;
        DmcAddress = DmcAddress == 0xFFFF ? (ushort)0x8000 : (ushort)(DmcAddress + 1);
        if (--_dmcBytesRemaining == 0 && _dmcLoop)
            RestartDmcSample();
    }

    private void RestartDmcSample()
    {
        DmcAddress = (ushort)(0xC000 + _dmcAddressLoad * 64);
        _dmcBytesRemaining = _dmcLengthLoad * 16 + 1;
    }

    public void TickCpuCycle()
    {
        // To do: tone/envelope/length/frame counters

        // The DMC timer clocks the output unit once per period. After 8 clocks the shift
        // register takes the next byte from the sample buffer, which empties it, and the DMC
        // DMA then fetches the following byte.
        if (_dmcTimer > 0)
        {
            _dmcTimer--;
            return;
        }
        _dmcTimer = DmcPeriods[_dmcRate] - 1;

        _dmcShifter >>= 1;
        if (--_dmcBitsRemaining == 0)
        {
            _dmcBitsRemaining = 8;
            if (_dmcBufferFull)
            {
                _dmcShifter = _dmcSampleBuffer;
                _dmcBufferFull = false;
            }
        }
    }
}
