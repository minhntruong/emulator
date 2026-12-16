namespace Nmos6502.Tests;

[TestClass]
public sealed class Mos6510PortTests
{
    [TestMethod]
    public void AfterResetAllLinesAreInputsAndReadHigh()
    {
        var port = new Mos6510Port(new Ram());
        port.Reset();
        Assert.AreEqual(0x00, port.Read(0x0000));
        Assert.AreEqual(0xFF, port.Read(0x0001));
        Assert.IsTrue(port.LoRam && port.HiRam && port.CharEn);
    }

    [TestMethod]
    public void OutputLinesDriveTheWrittenValue()
    {
        var port = new Mos6510Port(new Ram()) { ExternalInputs = 0xEF }; // PLAY pressed: P4 low
        int changes = 0;
        port.PinsChanged += _ => changes++;
        port.Write(0x0000, 0x2F); // KERNAL defaults
        port.Write(0x0001, 0x35); // HIRAM off
        Assert.IsFalse(port.HiRam);
        Assert.IsTrue(port.LoRam);
        Assert.AreEqual(0, port.Read(0x0001) & 0x10, "the sense line is an input and reads the button");
        Assert.AreEqual(2, changes);
    }

    [TestMethod]
    public void OtherAddressesGoToTheBusBelow()
    {
        var ram = new Ram();
        var port = new Mos6510Port(ram);
        port.Write(0x1234, 0x56);
        Assert.AreEqual(0x56, ram.Memory[0x1234]);
        Assert.AreEqual(0x56, port.Read(0x1234));
    }
}
