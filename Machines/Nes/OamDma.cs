using Claude6502;

namespace Nes;

// The 2A03's sprite DMA. A write of page $XX to $4014 copies $XX00-$XXFF to $2004, the PPU's
// OAM data port, in 513 or 514 CPU cycles (https://www.nesdev.org/wiki/DMA):
// 1) Halt: the DMA pulls RDY low on the cycle after the write. RDY does not stop a write, so
//          it waits for the CPU's first read cycle, which the halted CPU repeats.
// 2) Alignment: one more repeated read if the next cycle is a put cycle.
// 3) 256 pairs: read a byte on a get cycle, write it to $2004 on the put cycle after.
//    When a DMC DMA takes a get cycle, the put after it has nothing to write and becomes
//    one more alignment cycle.
//    While halted the CPU keeps its address on the bus and repeats its read; during the
//    512 transfer cycles the bus belongs to the DMA, and the CPU must not be clocked.
public sealed class OamDma
{
    // The most cycles one transfer can take: halt, alignment and 256 reads and writes.
    public const int MaxCycles = 514;

    private const ushort OamData = 0x2004;

    private enum Phase : byte { Idle, Halt, Align, Transfer }

    private Phase _phase;
    private byte _page;
    private int _index;   // bytes written to $2004 so far
    private byte _data;   // the byte read on the last get cycle
    private bool _hasData; // a byte was read and not yet written

    // True from the write to $4014 until the last byte is written: RDY is held low.
    public bool Active => _phase != Phase.Idle;

    // A write to $4014. The transfer starts on the next cycle.
    public void Start(byte page)
    {
        _page = page;
        _index = 0;
        _hasData = false;
        _phase = Phase.Halt;
    }

    public void Reset() => _phase = Phase.Idle;

    public bool Tick(bool cpuIsWriting, bool getCycle, IBus bus)
    {
        // Runs one CPU cycle of an active transfer.
        // - cpuIsWriting: The CPU's coming cycle is a write, which RDY cannot stop.
        // - getCycle: This is a get (read) cycle; get and put cycles alternate.
        // - bus: The bus the DMA reads from and writes to.
        // returns: True if the DMA used the bus this cycle; false if the CPU must be clocked (held by RDY).

        switch (_phase)
        {
            case Phase.Halt:
                if (cpuIsWriting == false)
                    _phase = Phase.Align;   // halted: this cycle is the CPU's repeated read
                return false;

            case Phase.Align:
                if (!getCycle)
                    return false;           // the CPU repeats its read once more
                _phase = Phase.Transfer;
                goto case Phase.Transfer;

            case Phase.Transfer:
                // Perform the actual transfer
                if (getCycle)
                {
                    // On a get cycle, we read the data
                    _data = bus.Read((ushort)(_page << 8 | _index));
                    _hasData = true;
                }
                else
                {
                    if (!_hasData)
                        return false;   // the get was taken by the DMC DMA: realign

                    // On a put cycle, we write the data
                    bus.Write(OamData, _data);
                    _hasData = false;
                    if (++_index == 256)
                        _phase = Phase.Idle;  // Set Phase.Idle change the Active flag to false, which signals Machine
                }
                return true;

            default:
                return false;
        }
    }
}
