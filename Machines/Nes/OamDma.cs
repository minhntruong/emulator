using Claude6502;

namespace Nes;

/// <summary>
/// The 2A03's sprite DMA. A write of page $XX to $4014 copies $XX00-$XXFF to $2004, the PPU's
/// OAM data port, in 513 or 514 CPU cycles (https://www.nesdev.org/wiki/DMA):
/// <list type="number">
/// <item>Halt: the DMA pulls RDY low on the cycle after the write. RDY does not stop a write, so
/// it waits for the CPU's first read cycle, which the halted CPU repeats.</item>
/// <item>Alignment: one more repeated read if the next cycle is a put cycle.</item>
/// <item>256 pairs: read a byte on a get cycle, write it to $2004 on the put cycle after.</item>
/// </list>
/// While halted the CPU keeps its address on the bus and repeats its read; during the
/// 512 transfer cycles the bus belongs to the DMA, and the CPU must not be clocked.
/// </summary>
public sealed class OamDma
{
    /// <summary>The most cycles one transfer can take: halt, alignment and 256 reads and writes.</summary>
    public const int MaxCycles = 514;

    private const ushort OamData = 0x2004;

    private enum Phase : byte { Idle, Halt, Align, Transfer }

    private Phase _phase;
    private byte _page;
    private int _index;   // bytes written to $2004 so far
    private byte _data;   // the byte read on the last get cycle

    /// <summary>True from the write to $4014 until the last byte is written: RDY is held low.</summary>
    public bool Active => _phase != Phase.Idle;

    /// <summary>A write to $4014. The transfer starts on the next cycle.</summary>
    public void Start(byte page)
    {
        _page = page;
        _index = 0;
        _phase = Phase.Halt;
    }

    public void Reset() => _phase = Phase.Idle;

    /// <summary>
    /// Runs one CPU cycle of an active transfer.
    /// </summary>
    /// <param name="cpuIsWriting">The CPU's coming cycle is a write, which RDY cannot stop.</param>
    /// <param name="getCycle">This is a get (read) cycle; get and put cycles alternate.</param>
    /// <param name="bus">The bus the DMA reads from and writes to.</param>
    /// <returns>True if the DMA used the bus this cycle; false if the CPU must be clocked (held by RDY).</returns>
    public bool Clock(bool cpuIsWriting, bool getCycle, IBus bus)
    {
        switch (_phase)
        {
            case Phase.Halt:
                if (!cpuIsWriting)
                    _phase = Phase.Align;   // halted: this cycle is the CPU's repeated read
                return false;

            case Phase.Align:
                if (!getCycle)
                    return false;           // the CPU repeats its read once more
                _phase = Phase.Transfer;
                goto case Phase.Transfer;

            case Phase.Transfer:
                if (getCycle)
                {
                    _data = bus.Read((ushort)(_page << 8 | _index));
                }
                else
                {
                    bus.Write(OamData, _data);
                    if (++_index == 256)
                        _phase = Phase.Idle;
                }
                return true;

            default:
                return false;
        }
    }
}
