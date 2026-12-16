using Mos6545;
using Nmos6502;
using PetEmulator;

namespace PetEmulator.Tests;

[TestClass]
public class PetMachineTests
{
    [TestMethod]
    public void Reset_JumpsToKernalResetVector()
    {
        var crtc = new Crtc6545();
        var bus = new PetBus(crtc);
        var cpu = new Cpu(bus);
        cpu.Reset();

        ushort expectedVector = (ushort)(RealRoms.Kernal[0xFFC] | (RealRoms.Kernal[0xFFD] << 8));
        Assert.AreEqual(expectedVector, cpu.PC,
            "PC should start at the address stored in the Kernal's reset vector ($FFFC/$FFFD).");
    }

    [TestMethod]
    public void RealRoms_LoadAtExpectedSizes()
    {
        Assert.AreEqual(RealRoms.BasicSize, RealRoms.Basic.Length);
        Assert.AreEqual(RealRoms.BasicHighSize, RealRoms.BasicHigh.Length);
        Assert.AreEqual(RealRoms.EditorSize, RealRoms.Editor.Length);
        Assert.AreEqual(RealRoms.KernalSize, RealRoms.Kernal.Length);
    }

    [TestMethod]
    public void Cpu_BootsToBasicReadyPrompt()
    {
        var crtc = new Crtc6545();
        var bus = new PetBus(crtc);
        var cpu = new Cpu(bus);
        bus.AttachCpu(cpu);
        cpu.Reset();

        // With the full 8K BASIC-2 ROM pair ($C000+$D000) present, the Kernal should hand
        // off to BASIC's cold-start code, which clears/tests RAM (slow: ~5 cycles/byte over
        // 32 KB) and then prints the "READY." prompt to screen RAM.
        cpu.Run(2_000_000);

        // PET screen codes aren't ASCII (e.g. 'A'=0x01, space=0x20); translate before matching.
        var screenChars = new char[PetBus.ScreenSize];
        for (int i = 0; i < PetBus.ScreenSize; i++)
            screenChars[i] = ScreenCodeToAscii(bus.ScreenRam[i]);
        string screen = new string(screenChars);
        StringAssert.Contains(screen, "READY.", $"PC={cpu.PC:X4} A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2}. Screen RAM did not contain the BASIC READY prompt. Screen dump: {screen}");
    }

    private static char ScreenCodeToAscii(byte code) => code switch
    {
        0x00 => '@',
        >= 0x01 and <= 0x1A => (char)('A' + (code - 0x01)),
        >= 0x20 and <= 0x3F => (char)code,
        _ => '?',
    };
}


