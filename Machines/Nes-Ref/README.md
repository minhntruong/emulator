# NES-Ref

A self-contained NES (NTSC) emulator in C# / .NET 11 with a MonoGame (DesktopGL) front end.
It is independent of the other projects in this repo (it has its own 2A03 core).

## Run

```
dotnet run --project Machines/Nes-Ref -c Release -- path/to/game.nes
```

Or start it without arguments and drop a `.nes` file onto the window.
Battery-backed RAM is saved next to the ROM as `<rom>.sav`.

| Key | Action |
| --- | --- |
| Arrow keys | D-pad |
| X / Z | A / B |
| Enter | Start |
| Right Shift / Space | Select |
| Tab (hold) | Fast forward |
| P | Pause; `.` steps one frame while paused |
| F2 / F3 | Reset / power cycle |
| F4 | Show / hide the overscan area (top and bottom 8 lines, hidden by default; start with `--overscan` to show it) |
| F11 or Alt+Enter | Full screen |
| Esc | Quit |

Game pads 1 and 2 map to controllers 1 and 2 (right face button = A, bottom/left = B).

Headless modes for testing:

```
NesRef --test rom.nes [seconds]   # blargg-style test ROMs ($6000 status protocol)
NesRef --nestest nestest.nes      # nestest automation mode, reports $02/$03
NesRef --bench rom.nes [frames]   # speed measurement
```

## Test status

These pass in headless mode: nestest, instr_test-v5 (official_only and all_instrs), instr_timing, instr_misc, cpu_interrupts_v2, ppu_vbl_nmi, apu_test, oam_read, ppu_open_bus, cpu_dummy_writes (ppumem and oam) and mmc3_test_2 (1–5). Klaus Dormann's 6502 functional test passes everything up to the decimal-mode section, which the 2A03 doesn't have.

## Layout

- `Core/Cpu.cs`: 2A03 CPU with all official and unofficial opcodes. Every bus access is one cycle and advances the PPU/APU. Interrupts are polled on the penultimate cycle (NMI hijacking included). OAM and DMC DMA stall the CPU.
- `Core/Ppu.cs`: dot-based 2C02 with loopy scrolling, per-dot background fetches and sprite evaluation (including the overflow bug). It also handles sprite-0 hit, odd-frame skip, emphasis and grayscale.
- `Core/Apu.cs`: pulse ×2, triangle, noise and DMC; the 4/5-step frame counter with IRQ; the non-linear mixer; output filters; and resampling to 44.1 kHz.
- `Core/Cartridge.cs`: iNES and NES 2.0 parsing.
- `Mappers/`: 0 NROM, 1 MMC1, 2 UxROM, 3 CNROM, 4 MMC3 (A12 IRQ), 7 AxROM, 9 MMC2, 10 MMC4, 11 Color Dreams, 66 GxROM, 71 Camerica.
- `Host/NesGame.cs`: MonoGame video (8:7 pixel aspect), audio (`DynamicSoundEffectInstance`, used as the master clock) and input.

## Not implemented

PAL timing, save states, Zapper and other expansion devices, and mappers not listed above.
