# Nmos6502: a 64doc-accurate NMOS 6502/6510 emulator

A C# emulator built from **64doc**, the NMOS 65xx instruction set documentation by John West and
Marko Mäkelä (<https://6502.org/users/andre/petindex/local/64doc.txt>).

| Project | What it is |
|---|---|
| `Nmos6502` | The library: `Cpu`, `IBus`, `Ram`, `RecordingBus`, `Mos6510Port`, `Opcodes`, `Disassembler` |
| `Nmos6502.Tests` | MSTest tests for the behaviour the document describes |
| `Nmos6502.Runner` | Console program: loads a binary and runs it until a trap, a JAM, or a cycle limit |

## What the document says and where it is in the code

| 64doc | Implementation |
|---|---|
| One bus access per cycle, with the per-mode tables of dummy reads/writes | Every `Read`/`Write` in [Cpu.cs](Nmos6502/Cpu.cs) is one cycle; `EffectiveAddress`, `Indexed` |
| RMW writes the unmodified value, then the new one | `Execute`, read-modify-write case |
| Indexed writes/RMW always read the unfixed address; reads only on page cross | `Indexed` |
| Zero page indexing wraps; `JMP ($xxFF)` takes its high byte from `$xx00` | `EffectiveAddress`, `JMP` case |
| Decimal ADC: Z from the binary sum, N/V before the high-nybble fixup | `Adc` |
| Decimal SBC: flags as in binary | `Sbc` |
| SLO RLA SRE RRA DCP ISB SAX LAX ANC ASR ARR SBX LAS NOPs | `ReadOperation`, `Modify` |
| ANE/LXA magic constant (varies by chip) | `Cpu.AneMagic`, `Cpu.LxaMagic` (default `$EE`) |
| SHA SHX SHY SHS: `value & (H+1)`, page cross corrupts the address high byte | `StoreAndHigh` |
| JAM opcodes halt until reset | `Cpu.Jammed` |
| IRQ level / NMI edge, polled before the last cycle; NMI can take over BRK/IRQ | `Poll`, `InterruptSequence`, `LoadVector` |
| Taken branch without page crossing delays interrupts by one instruction | `Branch` (`_skipPoll`) |
| RESET: three stack reads instead of writes, S − 3, I set, D unchanged | `Reset` |
| 6510 port at `$00`/`$01` (LORAM, HIRAM, CHAREN, cassette lines) | [Mos6510Port.cs](Nmos6502/Mos6510Port.cs) |

## Usage

```csharp
var ram = new Ram();
ram.Load(0x0400, program);
var cpu = new Cpu(ram) { PC = 0x0400 };
while (!cpu.Jammed) cpu.Step();   // one instruction (or interrupt sequence) per call
```

To get a C64-style memory map, put `Mos6510Port` in front of your own bus. It raises `PinsChanged` when
the banking lines change. Devices can assert `cpu.IrqLine` / `cpu.NmiLine` from inside their `IBus`
callbacks, which happen once per cycle.

```
dotnet run -c Release --project Nmos6502.Runner -- 6502_functional_test.bin --load 0 --start 400 --success 3469
```

## Verification

- Klaus Dormann's `6502_functional_test.bin`: **passes** (about 96.2 M cycles, about 170 MHz on a desktop).
- Tom Harte's SingleStepTests (`65x02/6502/v1`), all 244 non-JAM opcodes × 10,000 cases, comparing registers,
  memory **and every bus cycle**: **0 failures**.
- `dotnet test Nmos6502.Tests`: 56 tests, including `FunctionalTests`. It runs the Klaus Dormann binary from
  [TestPrograms/](Nmos6502.Tests/TestPrograms/) (source `.a65`, prebuilt `.bin` and `.lst`, GPL-3.0). If it
  fails, it prints the listing lines around the trap it stopped at.

## Simplifications

- Writes to `$00`/`$01` also reach the RAM underneath. On a C64 that RAM gets what the VIC-II left on the bus.
- RDY/DMA is not modelled, so the SHx "AND (H+1) disappears during DMA" effect does not happen.
- JAM only halts. The exact bus pattern while jammed is not reproduced.
