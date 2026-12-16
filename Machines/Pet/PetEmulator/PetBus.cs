using System;
using Mos6545;
using Nmos6502;

namespace PetEmulator;

/// <summary>
/// The original (non-CRTC) Commodore PET 2001/3000 memory map, built around the real
/// BASIC-2/Kernal-2 ROM set in <see cref="RealRoms"/>:
/// <list type="bullet">
/// <item>$0000-$7FFF: 32 KB of RAM.</item>
/// <item>$8000-$8FFF: screen RAM (1000 bytes, 40x25), mirrored across a 1 KB window.</item>
/// <item>$9000-$BFFF: open.</item>
/// <item>$C000-$CFFF, $D000-$DFFF: BASIC ROM (split across the two 4K chips).</item>
/// <item>$E000-$E7FF: Editor ROM.</item>
/// <item>$E810-$E813: PIA1 (keyboard/cassette). $E820-$E823: PIA2 (IEEE-488). $E840-$E84F: VIA.</item>
/// <item>$F000-$FFFF: Kernal ROM.</item>
/// </list>
/// Real hardware of this vintage has no CRTC chip at all - video timing came from fixed
/// discrete logic. The <see cref="Crtc6545"/> here is only used internally (pre-configured,
/// never touched by the CPU) to raster screen RAM for display; it stands in for that fixed
/// timing generator and is clocked once per CPU bus cycle, same as the real video hardware
/// shared the same master clock as the processor.
/// </summary>
public sealed class PetBus : IBus
{
    public const int ScreenColumns = 40;
    public const int ScreenRows = 25;
    public const int ScreenSize = ScreenColumns * ScreenRows; // 1000

    private readonly byte[] _ram = new byte[0x8000];
    private readonly Crtc6545 _crtc;
    private readonly Pia _pia1 = new();
    private readonly Pia _pia2 = new();
    private readonly Via _via = new();
    private Cpu? _cpu;

    /// <summary>The PET's keyboard matrix, scanned by the Kernal through PIA1 (see Tick()).
    /// Feed real key events into this to drive the emulated keyboard.</summary>
    public PetKeyboard Keyboard { get; } = new();

    /// <summary>The 1 KB screen-RAM window; only the first <see cref="ScreenSize"/> bytes are used.
    /// Shared directly with the renderer so the CRTC "reads" video memory without bus arbitration.</summary>
    public byte[] ScreenRam { get; } = new byte[0x400];

    /// <summary>Raised once per CPU bus cycle, right after the internal CRTC has been clocked.</summary>
    public event Action? CrtcClocked;

    /// <summary>True while PIA1, PIA2 or the VIA have an unacknowledged interrupt pending; the
    /// 6502's real IRQ line is these three devices wire-ORed together on the PET's main board.</summary>
    public bool IrqAsserted => _pia1.IrqAsserted || _pia2.IrqAsserted || _via.IrqAsserted;

    public PetBus(Crtc6545 crtc)
    {
        _crtc = crtc;
        ConfigureCrtc();
    }

    /// <summary>
    /// Real hardware of this vintage had no programmable CRTC; a fixed-frequency sync
    /// generator drove a 40x25 text screen. We configure our Crtc6545 directly here (the
    /// CPU/ROM never touches it) to reproduce that fixed timing, since the Editor ROM's
    /// screen-write routines wait on the blanking signal (see the PB5 wiring in Tick()).
    /// </summary>
    private void ConfigureCrtc()
    {
        const int scanLinesPerRow = 8;
        const int totalChars = ScreenColumns + 10;
        const int totalRows = ScreenRows + 3;

        SetCrtcRegister(Crtc6545.HorizontalTotal, totalChars - 1);
        SetCrtcRegister(Crtc6545.HorizontalDisplayed, ScreenColumns);
        SetCrtcRegister(Crtc6545.HorizontalSyncPosition, ScreenColumns + 2);
        SetCrtcRegister(Crtc6545.SyncWidths, 0x44);
        SetCrtcRegister(Crtc6545.VerticalTotal, totalRows - 1);
        SetCrtcRegister(Crtc6545.VerticalTotalAdjust, 0);
        SetCrtcRegister(Crtc6545.VerticalDisplayed, ScreenRows);
        SetCrtcRegister(Crtc6545.VerticalSyncPosition, ScreenRows + 1);
        SetCrtcRegister(Crtc6545.ModeControl, 0);
        SetCrtcRegister(Crtc6545.ScanLines, scanLinesPerRow - 1);
        SetCrtcRegister(Crtc6545.CursorStart, 0x60);
        SetCrtcRegister(Crtc6545.CursorEnd, scanLinesPerRow - 1);
        SetCrtcRegister(Crtc6545.StartAddressHigh, 0);
        SetCrtcRegister(Crtc6545.StartAddressLow, 0);
        SetCrtcRegister(Crtc6545.CursorHigh, 0);
        SetCrtcRegister(Crtc6545.CursorLow, 0);
    }

    private void SetCrtcRegister(int reg, int value)
    {
        _crtc.Write(false, (byte)reg);
        _crtc.Write(true, (byte)value);
    }

    /// <summary>Connects the CPU whose IrqLine should track <see cref="IrqAsserted"/>. Must be
    /// called once, after both the bus and the CPU are constructed (they reference each other).</summary>
    public void AttachCpu(Cpu cpu) => _cpu = cpu;

    private void Tick()
    {
        _crtc.Clock();
        CrtcClocked?.Invoke();
        _via.Tick();
        _pia1.SetCa1(_crtc.VSync); // stand-in for the real vertical-sync sense line
        // Real PET hardware wires VIA PB5 to the video "blanking" signal so the Editor ROM's
        // screen-write routines can wait for blanking before poking screen RAM (avoids
        // "snow"). Tie it to our internal CRTC's DisplayEnable so that wait loop (e.g. the
        // one at $E6EB in the Editor ROM) actually makes progress instead of spinning forever.
        _via.PortBInput = (byte)((_via.PortBInput & ~0x20) | (_crtc.DisplayEnable ? 0x00 : 0x20));
        // PIA1 Port A outputs the selected keyboard column (0-9); Port B reads that column's
        // row bits back in (active-low: 0 = key held down). Keep this fed every cycle so the
        // Kernal's column-select / row-read sequence (two back-to-back accesses) sees fresh data.
        _pia1.PortBInput = Keyboard.ReadColumn(_pia1.PortAOutput & 0x0F);
        if (_cpu is not null) _cpu.IrqLine = IrqAsserted;
    }

    public byte Read(ushort address)
    {
        Tick();

        if (address < 0x8000) return _ram[address];
        if (address < 0x9000) return ScreenRam[address & 0x3FF];
        if (address >= RealRoms.BasicBase && address < RealRoms.BasicBase + RealRoms.BasicSize)
            return RealRoms.Basic[address - RealRoms.BasicBase];
        if (address >= RealRoms.BasicHighBase && address < RealRoms.BasicHighBase + RealRoms.BasicHighSize)
            return RealRoms.BasicHigh[address - RealRoms.BasicHighBase];
        if (address >= RealRoms.EditorBase && address < RealRoms.EditorBase + RealRoms.EditorSize)
            return RealRoms.Editor[address - RealRoms.EditorBase];
        if (address is >= 0xE810 and <= 0xE813) return _pia1.Read(address - 0xE810);
        if (address is >= 0xE820 and <= 0xE823) return _pia2.Read(address - 0xE820);
        if (address is >= 0xE840 and <= 0xE84F) return _via.Read(address - 0xE840);
        if (address >= RealRoms.KernalBase) return RealRoms.Kernal[address - RealRoms.KernalBase];
        return 0xFF; // open bus
    }

    public void Write(ushort address, byte value)
    {
        Tick();

        if (address < 0x8000) { _ram[address] = value; return; }
        if (address < 0x9000) { ScreenRam[address & 0x3FF] = value; return; }
        if (address is >= 0xE810 and <= 0xE813) { _pia1.Write(address - 0xE810, value); return; }
        if (address is >= 0xE820 and <= 0xE823) { _pia2.Write(address - 0xE820, value); return; }
        if (address is >= 0xE840 and <= 0xE84F) { _via.Write(address - 0xE840, value); return; }
        // ROM and everything else ignores writes.
    }
}
