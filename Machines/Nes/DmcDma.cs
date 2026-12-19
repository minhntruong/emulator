using Claude6502;

namespace Nes;

// The 2A03's DMC DMA. It fetches one sample byte for the APU's DMC channel whenever the
// channel's sample buffer is empty and bytes remain (https://www.nesdev.org/wiki/DMA):
// 1) Scheduled: a load DMA (playback started with $4015) first tries to halt on the first get
//    cycle at least 3 cycles after the write. A reload DMA (the buffer was emptied by the output
//    unit) first tries on the next put cycle.
// 2) Halt: RDY goes low. RDY does not stop a write, so a halt on a CPU write cycle fails and is
//    tried again on the next cycle, whatever its kind.
// 3) Dummy: one cycle that does nothing.
// 4) Get: one more repeated read if this is a put cycle (alignment), then the sample byte is read.
// That is 3 or 4 cycles. While halted the CPU repeats its read; on the get cycle the bus belongs
// to the DMA, and the CPU must not be clocked.
// The DMC get takes priority over an OAM DMA get; the other cycles of the two overlap.
// Not emulated: the aborted and the unexpected DMA that some chips make when playback stops
// close to a reload.
public sealed class DmcDma(Apu apu)
{
    // The most cycles one fetch can take when it does not overlap an OAM DMA
    public const int MaxCycles = 4;

    private enum Phase : byte { Idle, Scheduled, Halt, Dummy, Get }

    private Phase _phase;
    private bool _haltOnGet;   // a load DMA halts on a get cycle, a reload DMA on a put cycle
    private int _wait;         // cycles before the first halt attempt

    // True while the DMA holds RDY low: from its first halt attempt to the sample read.
    public bool HoldsCpu => _phase >= Phase.Halt;

    public void Reset() => _phase = Phase.Idle;

    public bool Tick(bool cpuIsWriting, bool getCycle, IBus bus)
    {
        // Runs one CPU cycle.
        // - cpuIsWriting: The CPU's coming cycle is a write, which RDY cannot stop.
        // - getCycle: This is a get (read) cycle; get and put cycles alternate.
        // - bus: The bus the sample byte is read from.
        // returns: True if the DMA read the sample byte this cycle; the CPU must not be clocked.

        switch (_phase)
        {
            case Phase.Idle:
                if (!apu.DmcNeedsSample)
                    return false;
                _haltOnGet = apu.DmcLoadPending;
                _wait = _haltOnGet ? 2 : 0;   // a load starts 3 cycles after the $4015 write, at the earliest
                _phase = Phase.Scheduled;
                goto case Phase.Scheduled;

            case Phase.Scheduled:
                if (!apu.DmcNeedsSample)
                {
                    _phase = Phase.Idle;     // playback stopped before the halt
                    return false;
                }
                if (_wait > 0)
                {
                    _wait--;
                    return false;
                }
                if (getCycle != _haltOnGet)
                    return false;
                _phase = Phase.Halt;
                goto case Phase.Halt;

            case Phase.Halt:
                if (!cpuIsWriting)
                    _phase = Phase.Dummy;    // halted: this cycle is the CPU's repeated read
                return false;

            case Phase.Dummy:
                _phase = Phase.Get;
                return false;

            case Phase.Get:
                if (!getCycle)
                    return false;            // alignment: the CPU repeats its read once more
                _phase = Phase.Idle;
                if (!apu.DmcNeedsSample)
                    return false;            // playback stopped during the DMA
                apu.DmcFillSampleBuffer(bus.Read(apu.DmcAddress));
                return true;

            default:
                return false;
        }
    }
}
