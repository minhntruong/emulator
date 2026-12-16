using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mos6545.Tests;

/// <summary>One recorded character time of CRTC output.</summary>
internal readonly record struct Sample(int MA, int RA, bool HSync, bool VSync, bool De, bool Cursor);

[TestClass]
public class Crtc6545Tests
{
    // A tiny display: 10 chars/line (8 shown), 5 rows (3 shown), 2 scan lines/row.
    //   R0=9 R1=8 R2=8 R3=0x42 (VSYNC 4 lines, HSYNC 2 chars) R4=4 R5=0 R6=3 R7=3 R9=1
    private static Crtc6545 Small(byte r5 = 0, byte r8 = 0)
    {
        var c = new Crtc6545();
        Set(c, Crtc6545.HorizontalTotal, 9);
        Set(c, Crtc6545.HorizontalDisplayed, 8);
        Set(c, Crtc6545.HorizontalSyncPosition, 8);
        Set(c, Crtc6545.SyncWidths, 0x42);
        Set(c, Crtc6545.VerticalTotal, 4);
        Set(c, Crtc6545.VerticalTotalAdjust, r5);
        Set(c, Crtc6545.VerticalDisplayed, 3);
        Set(c, Crtc6545.VerticalSyncPosition, 3);
        Set(c, Crtc6545.ModeControl, r8);
        Set(c, Crtc6545.ScanLines, 1);
        Set(c, Crtc6545.CursorStart, 0);
        Set(c, Crtc6545.CursorEnd, 1);
        // Park the cursor somewhere it will not show unless a test moves it.
        Set(c, Crtc6545.CursorHigh, 0x3F);
        Set(c, Crtc6545.CursorLow, 0xFF);
        return c;
    }

    // Programs a register through the real two-port interface (RS=0 then RS=1).
    private static void Set(Crtc6545 c, int reg, byte value)
    {
        c.Write(false, (byte)reg);
        c.Write(true, value);
    }

    private static List<Sample> Run(Crtc6545 c, int clocks)
    {
        var list = new List<Sample>(clocks);
        for (int i = 0; i < clocks; i++)
        {
            c.Clock();
            list.Add(new Sample(c.MA, c.RA, c.HSync, c.VSync, c.DisplayEnable, c.Cursor));
        }
        return list;
    }

    // ---- CPU interface and registers ---------------------------------------------------

    [TestMethod]
    public void AddressRegister_IsFiveBits()
    {
        var c = new Crtc6545();
        c.Write(false, 0xFF);
        Assert.AreEqual(0x1F, c.AddressRegister);
        c.Write(false, 0x23);
        Assert.AreEqual(0x03, c.AddressRegister);
    }

    [TestMethod]
    public void WriteViaDataPort_GoesToSelectedRegister()
    {
        var c = new Crtc6545();
        c.Write(false, Crtc6545.HorizontalDisplayed);
        c.Write(true, 80);
        Assert.AreEqual(80, c[Crtc6545.HorizontalDisplayed]);
    }

    [DataTestMethod]
    [DataRow(Crtc6545.HorizontalTotal, 0xFF, 0xFF)]
    [DataRow(Crtc6545.HorizontalDisplayed, 0xFF, 0xFF)]
    [DataRow(Crtc6545.HorizontalSyncPosition, 0xFF, 0xFF)]
    [DataRow(Crtc6545.SyncWidths, 0xFF, 0xFF)]
    [DataRow(Crtc6545.VerticalTotal, 0xFF, 0x7F)]
    [DataRow(Crtc6545.VerticalTotalAdjust, 0xFF, 0x1F)]
    [DataRow(Crtc6545.VerticalDisplayed, 0xFF, 0x7F)]
    [DataRow(Crtc6545.VerticalSyncPosition, 0xFF, 0x7F)]
    [DataRow(Crtc6545.ScanLines, 0xFF, 0x1F)]
    [DataRow(Crtc6545.CursorStart, 0xFF, 0x7F)]
    [DataRow(Crtc6545.CursorEnd, 0xFF, 0x1F)]
    [DataRow(Crtc6545.StartAddressHigh, 0xFF, 0x3F)]
    [DataRow(Crtc6545.StartAddressLow, 0xFF, 0xFF)]
    [DataRow(Crtc6545.CursorHigh, 0xFF, 0x3F)]
    [DataRow(Crtc6545.CursorLow, 0xFF, 0xFF)]
    [DataRow(Crtc6545.UpdateAddressHigh, 0xFF, 0x3F)]
    [DataRow(Crtc6545.UpdateAddressLow, 0xFF, 0xFF)]
    public void RegisterWrite_KeepsOnlyImplementedBits(int reg, int written, int expected)
    {
        var c = new Crtc6545();
        Set(c, reg, (byte)written);
        Assert.AreEqual(expected, c[reg]);
    }

    [TestMethod]
    public void LightPenRegisters_AreReadOnly()
    {
        var c = new Crtc6545();
        Set(c, Crtc6545.LightPenHigh, 0x12);
        Set(c, Crtc6545.LightPenLow, 0x34);
        Assert.AreEqual(0, c[Crtc6545.LightPenHigh]);
        Assert.AreEqual(0, c[Crtc6545.LightPenLow]);
    }

    [DataTestMethod]
    [DataRow(Crtc6545.HorizontalTotal)]
    [DataRow(Crtc6545.VerticalTotal)]
    [DataRow(Crtc6545.VerticalTotalAdjust)]
    [DataRow(Crtc6545.ModeControl)]
    [DataRow(Crtc6545.CursorStart)]
    public void WriteOnlyRegisters_ReadAsZero(int reg)
    {
        var c = new Crtc6545();
        Set(c, reg, 0x15);
        c.Write(false, (byte)reg);
        Assert.AreEqual(0, c.Read(true));
    }

    [TestMethod]
    public void StartCursorAndUpdateAddress_ReadBack()
    {
        var c = new Crtc6545();
        Set(c, Crtc6545.StartAddressHigh, 0x12);
        Set(c, Crtc6545.StartAddressLow, 0x34);
        Set(c, Crtc6545.CursorHigh, 0x2A);
        Set(c, Crtc6545.CursorLow, 0x55);
        c.Write(false, Crtc6545.StartAddressHigh); Assert.AreEqual(0x12, c.Read(true));
        c.Write(false, Crtc6545.StartAddressLow); Assert.AreEqual(0x34, c.Read(true));
        c.Write(false, Crtc6545.CursorHigh); Assert.AreEqual(0x2A, c.Read(true));
        c.Write(false, Crtc6545.CursorLow); Assert.AreEqual(0x55, c.Read(true));
    }

    [TestMethod]
    public void DummyRegister31_ReadsZeroAndIsNotStored()
    {
        var c = new Crtc6545();
        Set(c, Crtc6545.UpdateStrobeRegister, 0xFF);
        c.Write(false, Crtc6545.UpdateStrobeRegister);
        Assert.AreEqual(0, c.Read(true));
    }

    // ---- Status register ---------------------------------------------------------------

    [TestMethod]
    public void Status_AfterConstruction_OnlyVerticalBlankIsSet()
    {
        // No rows are displayed while R6 = 0, so the scan counts as vertical blanking.
        var c = new Crtc6545();
        Assert.AreEqual(Crtc6545.StatusVerticalBlank, c.Read(false));
    }

    [TestMethod]
    public void Status_VerticalBlankFollowsDisplayedRows()
    {
        var c = Small();
        // Rows 0-2 displayed (6 scan lines of 10 clocks), rows 3-4 blank.
        Run(c, 10);
        Assert.AreEqual(0, c.Status & Crtc6545.StatusVerticalBlank);
        Run(c, 50);                       // finish row 2 -> now on row 3
        Assert.AreEqual(Crtc6545.StatusVerticalBlank, c.Status & Crtc6545.StatusVerticalBlank);
        Run(c, 40);                       // end of frame -> row 0 again
        Assert.AreEqual(0, c.Status & Crtc6545.StatusVerticalBlank);
    }

    [TestMethod]
    public void Status_VerticalBlankIncludesVerticalAdjust()
    {
        var c = Small(r5: 3);
        Run(c, 10 * 10);                  // all five 2-line rows
        Assert.IsTrue(c.VerticalBlanking);
        Assert.AreEqual(Crtc6545.StatusVerticalBlank, c.Status & Crtc6545.StatusVerticalBlank);
    }

    // ---- Horizontal timing -------------------------------------------------------------

    [TestMethod]
    public void HorizontalCounter_WrapsAfterR0Plus1Characters()
    {
        var c = Small();
        var s = Run(c, 25);
        // Display enable is high for characters 0..7, low for 8,9 and then high again at 10.
        for (int i = 0; i < 25; i++)
            Assert.AreEqual(i % 10 < 8, s[i].De, $"character {i}");
    }

    [TestMethod]
    public void Hsync_StartsAtR2AndLastsR3LowNibble()
    {
        var c = Small();
        var s = Run(c, 30);
        for (int i = 0; i < 30; i++)
        {
            int col = i % 10;
            Assert.AreEqual(col == 8 || col == 9, s[i].HSync, $"character {i}");
        }
    }

    [TestMethod]
    public void Hsync_WidthIsClippedAtEndOfLine()
    {
        var c = Small();
        Set(c, Crtc6545.SyncWidths, 0x45);  // 5 characters wide starting at 8, line ends at 9
        var s = Run(c, 20);
        Assert.IsTrue(s[8].HSync);
        Assert.IsTrue(s[9].HSync);
        Assert.IsFalse(s[10].HSync);
    }

    // ---- Vertical timing ---------------------------------------------------------------

    [TestMethod]
    public void RasterAddress_CountsScanLinesWithinRow()
    {
        var c = Small();
        var s = Run(c, 40);
        for (int i = 0; i < 40; i++)
            Assert.AreEqual((i / 10) % 2, s[i].RA, $"character {i}");
    }

    [TestMethod]
    public void DisplayEnable_OnlyForDisplayedRows()
    {
        var c = Small();
        var s = Run(c, 100);
        for (int i = 0; i < 100; i++)
        {
            int line = i / 10, row = line / 2, col = i % 10;
            Assert.AreEqual(row < 3 && col < 8, s[i].De, $"character {i}");
        }
    }

    [TestMethod]
    public void FrameLength_MatchesRegisters()
    {
        var c = Small();
        Assert.AreEqual(100, c.FrameLength);
        c = Small(r5: 3);
        Assert.AreEqual(130, c.FrameLength);
    }

    [TestMethod]
    public void Frame_RepeatsWithPeriodEqualToFrameLength()
    {
        var c = Small();
        var s = Run(c, 300);
        for (int i = 0; i < 200; i++)
            Assert.AreEqual(s[i], s[i + 100], $"character {i}");
    }

    [TestMethod]
    public void VerticalTotalAdjust_ExtendsFrameBySpecifiedLines()
    {
        var c = Small(r5: 3);
        var s = Run(c, 260);
        for (int i = 0; i < 130; i++)
            Assert.AreEqual(s[i].MA, s[i + 130].MA, $"character {i}");
        // During the adjust lines (clock 100..129) nothing is displayed.
        for (int i = 100; i < 130; i++)
            Assert.IsFalse(s[i].De, $"character {i}");
        // RA keeps counting through the adjust lines.
        Assert.AreEqual(0, s[100].RA);
        Assert.AreEqual(1, s[110].RA);
        Assert.AreEqual(2, s[120].RA);
    }

    [TestMethod]
    public void Vsync_StartsAtRowR7AndLastsR3HighNibbleLines()
    {
        var c = Small();
        var s = Run(c, 100);
        // Row 3 starts at scan line 6 (clock 60); VSYNC is 4 lines (40 clocks).
        for (int i = 0; i < 100; i++)
            Assert.AreEqual(i >= 60 && i < 100, s[i].VSync, $"character {i}");
    }

    [TestMethod]
    public void Vsync_ZeroWidthMeansSixteenLines()
    {
        var c = Small();
        Set(c, Crtc6545.SyncWidths, 0x02);   // vsync nibble 0
        Set(c, Crtc6545.VerticalSyncPosition, 0);
        var s = Run(c, 200);
        // Starts on line 0, lasts 16 lines = 160 clocks, even across the frame wrap.
        for (int i = 0; i < 200; i++)
            Assert.AreEqual(i < 160, s[i].VSync, $"character {i}");
    }

    // ---- Memory addressing -------------------------------------------------------------

    [TestMethod]
    public void StraightBinary_RowsAdvanceByHorizontalDisplayed()
    {
        var c = Small();
        var s = Run(c, 60);
        // Row 0, scan lines 0 and 1 repeat addresses 0..7; row 1 starts at 8.
        for (int col = 0; col < 8; col++)
        {
            Assert.AreEqual(col, s[col].MA);
            Assert.AreEqual(col, s[10 + col].MA);
            Assert.AreEqual(8 + col, s[20 + col].MA);
            Assert.AreEqual(16 + col, s[40 + col].MA);
        }
    }

    [TestMethod]
    public void StartAddress_OffsetsEveryAddress()
    {
        var c = Small();
        Set(c, Crtc6545.StartAddressHigh, 0x01);
        Set(c, Crtc6545.StartAddressLow, 0x00);
        var s = Run(c, 30);
        Assert.AreEqual(0x100, s[0].MA);
        Assert.AreEqual(0x107, s[7].MA);
        Assert.AreEqual(0x108, s[20].MA);
    }

    [TestMethod]
    public void StraightBinary_AddressWrapsAt14Bits()
    {
        var c = Small();
        Set(c, Crtc6545.StartAddressHigh, 0x3F);
        Set(c, Crtc6545.StartAddressLow, 0xFC);
        var s = Run(c, 8);
        Assert.AreEqual(0x3FFC, s[0].MA);
        Assert.AreEqual(0x3FFF, s[3].MA);
        Assert.AreEqual(0x0000, s[4].MA);
    }

    [TestMethod]
    public void RowColumn_HighByteIsRowLowByteIsColumn()
    {
        var c = Small(r8: Crtc6545.ModeRowColumn);
        var s = Run(c, 60);
        Assert.AreEqual(0x0000, s[0].MA);
        Assert.AreEqual(0x0007, s[7].MA);
        Assert.AreEqual(0x0100, s[20].MA);   // row 1, column 0
        Assert.AreEqual(0x0203, s[43].MA);   // row 2, column 3 (line 4, char 3)
    }

    [TestMethod]
    public void RowColumn_StartAddressRowAndColumnAreSeparate()
    {
        var c = Small(r8: Crtc6545.ModeRowColumn);
        Set(c, Crtc6545.StartAddressHigh, 0x05);
        Set(c, Crtc6545.StartAddressLow, 0xF0);
        var s = Run(c, 30);
        Assert.AreEqual(0x05F0, s[0].MA);
        Assert.AreEqual(0x05F8, s[8].MA);    // columns keep counting during blanking
        Assert.AreEqual(0x06F0, s[20].MA);
    }

    // ---- Cursor -------------------------------------------------------------------------

    private static void PlaceCursor(Crtc6545 c, int address, byte start = 0, byte end = 1)
    {
        Set(c, Crtc6545.CursorHigh, (byte)(address >> 8));
        Set(c, Crtc6545.CursorLow, (byte)address);
        Set(c, Crtc6545.CursorStart, start);
        Set(c, Crtc6545.CursorEnd, end);
    }

    [TestMethod]
    public void Cursor_ShowsOnMatchingAddressDuringItsScanLines()
    {
        var c = Small();
        PlaceCursor(c, 3, 1, 1);   // character 3, scan line 1 only
        var s = Run(c, 20);
        for (int i = 0; i < 20; i++)
            Assert.AreEqual(i == 13, s[i].Cursor, $"character {i}");
    }

    [TestMethod]
    public void Cursor_CoversRangeOfScanLinesInclusive()
    {
        var c = Small();
        PlaceCursor(c, 3, 0, 1);
        var s = Run(c, 20);
        Assert.IsTrue(s[3].Cursor);
        Assert.IsTrue(s[13].Cursor);
    }

    [TestMethod]
    public void Cursor_NeverShownOutsideDisplayArea()
    {
        var c = Small();
        PlaceCursor(c, 0x20);      // address that never occurs in the 24 displayed characters
        var s = Run(c, 100);
        Assert.IsFalse(s.Any(x => x.Cursor));
    }

    [TestMethod]
    public void Cursor_BlinkMode01_NoCursor()
    {
        var c = Small();
        PlaceCursor(c, 3, 0x20, 1);       // R10 bits 6-5 = 01
        Assert.IsFalse(Run(c, 400).Any(x => x.Cursor));
    }

    // Cursor on during `period/2` frames, off during the other half.
    private static List<bool> CursorPerFrame(Crtc6545 c, int frames)
    {
        var onFrames = new List<bool>();
        for (int f = 0; f < frames; f++)
            onFrames.Add(Run(c, 100).Any(x => x.Cursor));
        return onFrames;
    }

    [TestMethod]
    public void Cursor_BlinkMode00_IsSteady()
    {
        var c = Small();
        PlaceCursor(c, 3, 0x00, 1);
        Assert.IsTrue(CursorPerFrame(c, 40).All(on => on));
    }

    [TestMethod]
    public void Cursor_BlinkMode10_TogglesEveryEightFrames()
    {
        var c = Small();
        PlaceCursor(c, 3, 0x40, 1);
        var f = CursorPerFrame(c, 32);
        for (int i = 0; i < 32; i++)
            Assert.AreEqual((i & 8) == 0, f[i], $"frame {i}");
    }

    [TestMethod]
    public void Cursor_BlinkMode11_TogglesEverySixteenFrames()
    {
        var c = Small();
        PlaceCursor(c, 3, 0x60, 1);
        var f = CursorPerFrame(c, 64);
        for (int i = 0; i < 64; i++)
            Assert.AreEqual((i & 16) == 0, f[i], $"frame {i}");
    }

    // ---- Skew ---------------------------------------------------------------------------

    [TestMethod]
    public void DisplayEnableSkew_DelaysDisplayEnableOneCharacter()
    {
        var plain = Run(Small(), 30);
        var skew = Run(Small(r8: Crtc6545.ModeDisplayEnableSkew), 30);
        Assert.IsFalse(skew[0].De);
        for (int i = 1; i < 30; i++)
            Assert.AreEqual(plain[i - 1].De, skew[i].De, $"character {i}");
    }

    [TestMethod]
    public void CursorSkew_DelaysCursorOneCharacter()
    {
        var a = Small();
        PlaceCursor(a, 3, 0, 1);
        var b = Small(r8: Crtc6545.ModeCursorSkew);
        PlaceCursor(b, 3, 0, 1);
        var plain = Run(a, 30);
        var skew = Run(b, 30);
        Assert.IsTrue(plain[3].Cursor);
        Assert.IsFalse(skew[3].Cursor);
        Assert.IsTrue(skew[4].Cursor);
    }

    // ---- Light pen ----------------------------------------------------------------------

    [TestMethod]
    public void LightPen_CapturesAddressAtNextClock()
    {
        var c = Small();
        Run(c, 13);                   // next clock is character 3 on scan line 1
        c.LightPen = true;
        c.Clock();
        Assert.AreEqual(3, c.MA);
        Assert.AreEqual(Crtc6545.StatusLightPenFull, c.Status & Crtc6545.StatusLightPenFull);
        c.Write(false, Crtc6545.LightPenHigh);
        Assert.AreEqual(0, c.Read(true));
    }

    [TestMethod]
    public void LightPen_ReadingRegisterClearsFullFlag()
    {
        var c = Small();
        Run(c, 5);
        c.LightPen = true;
        c.Clock();
        c.Write(false, Crtc6545.LightPenLow);
        Assert.AreEqual(5, c.Read(true));
        Assert.AreEqual(0, c.Status & Crtc6545.StatusLightPenFull);
    }

    [TestMethod]
    public void LightPen_ReadingHighRegisterAlsoClearsFlag()
    {
        var c = Small();
        Run(c, 5);
        c.LightPen = true;
        c.Clock();
        c.Write(false, Crtc6545.LightPenHigh);
        c.Read(true);
        Assert.AreEqual(0, c.Status & Crtc6545.StatusLightPenFull);
    }

    [TestMethod]
    public void LightPen_OnlyRisingEdgeLatches()
    {
        var c = Small();
        Run(c, 5);
        c.LightPen = true;
        c.Clock();                    // latches address 5
        c.Write(false, Crtc6545.LightPenLow);
        c.Read(true);                 // clears flag
        Run(c, 3);                    // pen still high
        Assert.AreEqual(0, c.Status & Crtc6545.StatusLightPenFull);
        c.Write(false, Crtc6545.LightPenLow);
        Assert.AreEqual(5, c.Read(true));
    }

    [TestMethod]
    public void LightPen_SecondStrobeOverwritesCapture()
    {
        var c = Small();
        Run(c, 2);
        c.LightPen = true;
        c.Clock();                    // address 2
        c.LightPen = false;
        Run(c, 3);
        c.LightPen = true;
        c.Clock();                    // address 6
        c.Write(false, Crtc6545.LightPenLow);
        Assert.AreEqual(6, c.Read(true));
    }

    [TestMethod]
    public void LightPen_RowColumnModeStoresRowAndColumn()
    {
        var c = Small(r8: Crtc6545.ModeRowColumn);
        Run(c, 24);                   // next clock is line 2 (row 1), char 4
        c.LightPen = true;
        c.Clock();
        c.Write(false, Crtc6545.LightPenHigh);
        Assert.AreEqual(1, c.Read(true));
        c.Write(false, Crtc6545.LightPenLow);
        Assert.AreEqual(4, c.Read(true));
    }

    // ---- Transparent addressing / update ------------------------------------------------

    private static Crtc6545 Transparent(bool interleave)
    {
        var c = Small(r8: (byte)(Crtc6545.ModeTransparent | (interleave ? Crtc6545.ModeUpdateInterleave : 0)));
        return c;
    }

    [TestMethod]
    public void UpdateAddress_IsReadableAndWritable()
    {
        var c = new Crtc6545();
        Set(c, Crtc6545.UpdateAddressHigh, 0x1A);
        Set(c, Crtc6545.UpdateAddressLow, 0x2B);
        Assert.AreEqual(0x1A2B, c.UpdateAddress);
        c.Write(false, Crtc6545.UpdateAddressLow);
        Assert.AreEqual(0x2B, c.Read(true));
    }

    [TestMethod]
    public void Update_InterleaveStrobesNextClockAndIncrements()
    {
        var c = Transparent(interleave: true);
        Set(c, Crtc6545.UpdateAddressHigh, 0x00);
        Set(c, Crtc6545.UpdateAddressLow, 0x10);
        var strobes = new List<int>();
        c.UpdateStrobe += strobes.Add;

        Set(c, Crtc6545.UpdateStrobeRegister, 0);   // MPU access to R31
        Assert.AreEqual(0, c.Status & Crtc6545.StatusUpdateReady);
        c.Clock();
        CollectionAssert.AreEqual(new[] { 0x10 }, strobes);
        Assert.AreEqual(Crtc6545.StatusUpdateReady, c.Status & Crtc6545.StatusUpdateReady);
        Assert.AreEqual(0x11, c.UpdateAddress);
        c.Write(false, Crtc6545.UpdateAddressLow);
        Assert.AreEqual(0x11, c.Read(true));
    }

    [TestMethod]
    public void Update_BlankingModeWaitsForBlankedCharacter()
    {
        var c = Transparent(interleave: false);
        Set(c, Crtc6545.UpdateAddressLow, 0x20);
        var strobeAt = new List<long>();
        c.UpdateStrobe += _ => strobeAt.Add(c.Cycles);

        Run(c, 3);                                  // inside the displayed area
        Set(c, Crtc6545.UpdateStrobeRegister, 0);
        Assert.AreEqual(0, strobeAt.Count);
        Run(c, 10);
        Assert.AreEqual(1, strobeAt.Count);
        Assert.AreEqual(9, strobeAt[0]);            // clocks 1..8 displayed, 9th is first blanked character
    }

    [TestMethod]
    public void Update_OnlyOneStrobePerR31Access()
    {
        var c = Transparent(interleave: true);
        int count = 0;
        c.UpdateStrobe += _ => count++;
        Set(c, Crtc6545.UpdateStrobeRegister, 0);
        Run(c, 50);
        Assert.AreEqual(1, count);
    }

    [TestMethod]
    public void Update_ReadingR31AlsoRequestsUpdateAndClearsReady()
    {
        var c = Transparent(interleave: true);
        Set(c, Crtc6545.UpdateStrobeRegister, 0);
        c.Clock();
        Assert.AreNotEqual(0, c.Status & Crtc6545.StatusUpdateReady);
        c.Write(false, Crtc6545.UpdateStrobeRegister);
        c.Read(true);
        Assert.AreEqual(0, c.Status & Crtc6545.StatusUpdateReady);
        c.Clock();
        Assert.AreNotEqual(0, c.Status & Crtc6545.StatusUpdateReady);
    }

    [TestMethod]
    public void Update_NotTriggeredInSharedMemoryMode()
    {
        var c = Small();                            // R8 bit 3 = 0
        int count = 0;
        c.UpdateStrobe += _ => count++;
        Set(c, Crtc6545.UpdateStrobeRegister, 0);
        Run(c, 50);
        Assert.AreEqual(0, count);
        Assert.AreEqual(0, c.Status & Crtc6545.StatusUpdateReady);
    }

    [TestMethod]
    public void Update_AddressWrapsAt14Bits()
    {
        var c = Transparent(interleave: true);
        Set(c, Crtc6545.UpdateAddressHigh, 0x3F);
        Set(c, Crtc6545.UpdateAddressLow, 0xFF);
        Set(c, Crtc6545.UpdateStrobeRegister, 0);
        c.Clock();
        Assert.AreEqual(0, c.UpdateAddress);
    }

    // ---- Reset --------------------------------------------------------------------------

    [TestMethod]
    public void Reset_HoldsCountersAndOutputsLow()
    {
        var c = Small();
        PlaceCursor(c, 0);
        Run(c, 37);
        c.Reset = true;
        var s = Run(c, 20);
        Assert.IsTrue(s.All(x => x == new Sample(0, 0, false, false, false, false)));
        Assert.AreEqual(0, c.Row);
        Assert.AreEqual(0, c.ScanLine);
        Assert.AreEqual(0, c.Column);
    }

    [TestMethod]
    public void Reset_LeavesControlRegistersUnaffected()
    {
        var c = Small();
        c.Reset = true;
        Run(c, 5);
        Assert.AreEqual(9, c[Crtc6545.HorizontalTotal]);
        Assert.AreEqual(8, c[Crtc6545.HorizontalDisplayed]);
    }

    [TestMethod]
    public void Reset_ScanRestartsFromTopLeftWhenReleased()
    {
        var c = Small();
        Run(c, 37);
        c.Reset = true;
        Run(c, 3);
        c.Reset = false;
        var s = Run(c, 100);
        var fresh = Run(Small(), 100);
        CollectionAssert.AreEqual(fresh, s);
    }

    [TestMethod]
    public void Reset_CanStillBeProgrammedWhileAsserted()
    {
        var c = new Crtc6545();
        c.Reset = true;
        Set(c, Crtc6545.HorizontalTotal, 0x42);
        Assert.AreEqual(0x42, c[Crtc6545.HorizontalTotal]);
    }

    // ---- Realistic configuration --------------------------------------------------------

    [TestMethod]
    public void Pet80Column_FrameIsRoughly50Hz()
    {
        // Typical 80x25 programming with 8-line characters at a 1 MHz character clock.
        var c = new Crtc6545();
        byte[] regs = { 0x63, 0x50, 0x55, 0x08, 0x1E, 0x03, 0x19, 0x1C, 0x00, 0x07 };
        for (int i = 0; i < regs.Length; i++) Set(c, i, regs[i]);

        // (R0+1) * ((R4+1)*(R9+1)+R5) = 100 * (31*8+3) = 25100 clocks per frame.
        Assert.AreEqual(25100, c.FrameLength);

        long hsyncRising = 0, vsyncRising = 0;
        bool lastH = false, lastV = false;
        for (int i = 0; i < 25100 * 2; i++)
        {
            c.Clock();
            if (c.HSync && !lastH) hsyncRising++;
            if (c.VSync && !lastV) vsyncRising++;
            lastH = c.HSync; lastV = c.VSync;
        }
        Assert.AreEqual(2 * 251, hsyncRising);
        Assert.AreEqual(2, vsyncRising);
    }
}
