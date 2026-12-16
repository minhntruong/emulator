namespace BenEater.Tests;

// The HD44780 on its own, driven pin by pin.
[TestClass]
public class LcdTests
{
    private Lcd44780 _lcd = null!;

    [TestInitialize]
    public void Setup() => _lcd = new Lcd44780();

    // One E pulse: up, then down. The LCD takes the byte on the way down.
    private void Pulse(bool rs, byte data, bool rw = false)
    {
        _lcd.Update(rs, rw, false, data);
        _lcd.Update(rs, rw, true, data);
        _lcd.Update(rs, rw, false, data);
    }

    private void Command(byte c) => Pulse(false, c);
    private void Text(string s) { foreach (char c in s) Pulse(true, (byte)c); }

    // 4-bit mode: only DB4-DB7 count, high half first.
    private void Pulse4(bool rs, byte value)
    {
        Pulse(rs, (byte)(value & 0xF0));
        Pulse(rs, (byte)(value << 4));
    }

    private void Init8()
    {
        Command(0x38);   // 8-bit, 2 lines, 5x8
        Command(0x0E);   // display on, cursor on
        Command(0x06);   // move right
        Command(0x01);   // clear
    }

    [TestMethod]
    public void EightBit_HelloWorld()
    {
        Init8();
        Text("Hello, world!");
        Assert.AreEqual("Hello, world!   ", _lcd.Line(0));
        Assert.AreEqual("                ", _lcd.Line(1));
        Assert.AreEqual(13, _lcd.AddressCounter);
    }

    [TestMethod]
    public void NothingShows_UntilTheDisplayIsOn()
    {
        Command(0x38);
        Text("Hi");
        Assert.AreEqual("                ", _lcd.Line(0));
        Command(0x0C);
        Assert.AreEqual("Hi              ", _lcd.Line(0));
    }

    [TestMethod]
    public void SecondLine_StartsAtAddress40()
    {
        Init8();
        Command(0x80 | 0x40);
        Text("line two");
        Assert.AreEqual("line two        ", _lcd.Line(1));
    }

    [TestMethod]
    public void AddressCounter_JumpsFrom27To40_InTwoLineMode()
    {
        Init8();
        Command(0x80 | 0x27);
        Text("ab");
        Assert.AreEqual((byte)'a', _lcd.PeekDdram(0x27));
        Assert.AreEqual((byte)'b', _lcd.PeekDdram(0x40));
        Assert.AreEqual(0x41, _lcd.AddressCounter);
    }

    [TestMethod]
    public void DisplayShift_MovesTheWindow()
    {
        Init8();
        Text("0123456789ABCDEFG");
        Command(0x18);                         // shift the display left
        Assert.AreEqual("123456789ABCDEFG", _lcd.Line(0));
    }

    [TestMethod]
    public void ReadingBusyFlagAndAddress_WhileEIsHigh()
    {
        Init8();
        Text("abc");
        _lcd.Update(false, true, true, 0xFF);   // RS=0, RW=1, E high
        Assert.AreEqual((byte)0x03, _lcd.DataOut, "not busy, address 3");
        _lcd.Update(false, true, false, 0xFF);
        Assert.IsNull(_lcd.DataOut, "E low: the LCD lets go of the pins");
    }

    [TestMethod]
    public void ReadingData_MovesTheAddressOn()
    {
        Init8();
        Text("xy");
        Command(0x80);                          // back to address 0
        _lcd.Update(true, true, true, 0xFF);
        Assert.AreEqual((byte)'x', _lcd.DataOut);
        _lcd.Update(true, true, false, 0xFF);
        _lcd.Update(true, true, true, 0xFF);
        Assert.AreEqual((byte)'y', _lcd.DataOut);
    }

    [TestMethod]
    public void BusyFlag_WhenSimulated()
    {
        _lcd.SimulateBusy = true;
        Init8();                               // ends with clear: 1.52 ms
        Assert.IsTrue(_lcd.Busy);
        _lcd.Update(false, true, true, 0xFF);
        Assert.AreEqual(0x80, _lcd.DataOut!.Value & 0x80);
        _lcd.Update(false, true, false, 0xFF);

        for (int i = 0; i < 1520; i++) _lcd.Step();   // 1,520 cycles at 1 MHz
        Assert.IsFalse(_lcd.Busy);
    }

    [TestMethod]
    public void FourBitMode_TwoHalvesMakeAByte()
    {
        // Power-on is 8-bit. With only DB4-DB7 wired, the first "function set,
        // 4-bit" goes as one half; the unwired DB0-DB3 read high.
        Pulse(false, 0x20 | 0x0F);
        Assert.IsFalse(_lcd.EightBitMode);

        Pulse4(false, 0x28);                   // 4-bit, 2 lines, 5x8
        Pulse4(false, 0x0E);
        Pulse4(false, 0x06);
        Pulse4(false, 0x01);
        foreach (char c in "4 bits") Pulse4(true, (byte)c);

        Assert.IsTrue(_lcd.TwoLines);
        Assert.AreEqual("4 bits          ", _lcd.Line(0));
    }

    [TestMethod]
    public void FourBitMode_ReadsComeInTwoHalves()
    {
        Pulse(false, 0x2F);
        Pulse4(false, 0x28); Pulse4(false, 0x0C); Pulse4(false, 0x06);
        Command4(0x80 | 0x15);

        _lcd.Update(false, true, true, 0xFF);
        Assert.AreEqual((byte)0x10, _lcd.DataOut, "high half of $15 on DB4-DB7");
        _lcd.Update(false, true, false, 0xFF);
        _lcd.Update(false, true, true, 0xFF);
        Assert.AreEqual((byte)0x50, _lcd.DataOut, "then the low half");
        _lcd.Update(false, true, false, 0xFF);

        void Command4(byte c) => Pulse4(false, c);
    }

    [TestMethod]
    public void Wiring_FourBitOnPortB()
    {
        var w = LcdWiring.FourBitPortB;
        var (rs, rw, e, data) = w.ToLcd(0x00, 0b0101_1010);   // E and RS up, data 1010
        Assert.IsTrue(rs); Assert.IsFalse(rw); Assert.IsTrue(e);
        Assert.AreEqual(0xAF, data, "PB0-PB3 go to DB4-DB7; DB0-DB3 have no wire and read 1");
        Assert.AreEqual(((byte)0x0F, (byte)0x0C), w.FromLcd(0xC0));
    }
}
