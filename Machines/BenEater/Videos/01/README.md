- CPU installed
- Ability to set data byte (not yet implemented; input is fixed at `$EA`)
- Slow speed running clock (3 Hz)
- Interrupt per clock signal (not yet implemented)
- Single-step clock
- Display Address, r/w, Data

Run `dotnet run --project src\BenEater_01.csproj` from this directory. The CPU starts
paused; **Step** advances one clock cycle and pauses the clock, while **Run 3 Hz**
starts the clock and changes to **Pause**. The first cycle asserts reset. The data
input is wired to `$EA`, so the reset vector is `$EAEA`. Use Space/S to step, G to
run or pause, and Q/Esc to quit. Mouse buttons are supported on Windows; use the
keyboard shortcuts on other platforms.

The processor defaults to the cycle-stepped `Wdc65C02` from the Claude6502 project;
pass `-- --65c02` to select it explicitly or `-- --arlet` to use the Arlet core instead.
The status line shows which one is running.

ec3f r ea
ec3f r ea
ffff r ea
ec3f r ea
0145 r ea
0144 r ea
0143 r ea
fffc r ea
fffd r ea
eaea r ea
