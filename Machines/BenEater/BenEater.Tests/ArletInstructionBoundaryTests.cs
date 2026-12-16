using Arlet.Cpu6502;

namespace BenEater.Tests;

[TestClass]
public class ArletInstructionBoundaryTests
{
    private static ArletComputer CreateComputer(params byte[] program)
    {
        var computer = new ArletComputer();
        computer.Memory[0xFFFC] = 0x00;
        computer.Memory[0xFFFD] = 0x80;
        computer.Load(0x8000, program);
        computer.Tick(reset: true);
        for (int i = 0; i < 6; i++)
            computer.Tick();
        return computer;
    }

    [TestMethod]
    public void Boundary_FollowsDecodeAndPreviousInstructionWriteback()
    {
        var computer = CreateComputer(0xA9, 0x80, 0xEA, 0xEA); // LDA #$80; NOP; NOP
        var cpu = computer.Cpu;

        Assert.IsFalse(cpu.IsAtInstructionBoundary);
        computer.Tick(); // fetch LDA
        Assert.AreEqual(State.DECODE, cpu.State);
        Assert.IsFalse(cpu.IsAtInstructionBoundary);

        computer.Tick(); // decode LDA
        Assert.IsTrue(cpu.IsAtInstructionBoundary);
        Assert.AreEqual((byte)0, cpu.A);

        computer.Tick(); // fetch NOP and execute LDA's ALU operation
        Assert.IsFalse(cpu.IsAtInstructionBoundary);
        Assert.AreEqual(State.DECODE, cpu.State);
        Assert.AreEqual((byte)0, cpu.A);

        computer.Tick(); // decode NOP and commit LDA
        Assert.IsTrue(cpu.IsAtInstructionBoundary);
        Assert.AreEqual((byte)0x80, cpu.A);
        Assert.IsTrue(cpu.N);
        Assert.IsFalse(cpu.Z);

        computer.Tick(); // execute NOP
        Assert.IsFalse(cpu.IsAtInstructionBoundary);
        computer.Tick(); // decode the next NOP
        Assert.IsTrue(cpu.IsAtInstructionBoundary);
    }

    [TestMethod]
    public void Boundary_IsRetainedDuringStall_AndClearedOnReset()
    {
        var computer = CreateComputer(0xEA, 0xEA, 0xEA);
        computer.Tick(); // fetch NOP
        computer.Tick(); // decode NOP
        Assert.IsTrue(computer.Cpu.IsAtInstructionBoundary);

        computer.Rdy = false;
        computer.Tick();
        Assert.IsTrue(computer.Cpu.IsAtInstructionBoundary);
        Assert.AreEqual(State.REG, computer.Cpu.State);

        computer.Rdy = true;
        computer.Tick(); // execute NOP
        Assert.IsFalse(computer.Cpu.IsAtInstructionBoundary);
        computer.Rdy = false;
        computer.Tick(); // stall in DECODE
        Assert.IsFalse(computer.Cpu.IsAtInstructionBoundary);
        computer.Rdy = true;
        computer.Tick(); // decode the next NOP
        Assert.IsTrue(computer.Cpu.IsAtInstructionBoundary);

        computer.Tick(reset: true);
        Assert.IsFalse(computer.Cpu.IsAtInstructionBoundary);
    }

    [TestMethod]
    public void UnsupportedOpcode_DoesNotReportSuccessfulDecode()
    {
        var computer = CreateComputer(0x02, 0x02, 0x02);
        computer.Tick(); // fetch unsupported opcode
        computer.Tick(); // decode remains stuck

        Assert.AreEqual(State.DECODE, computer.Cpu.State);
        Assert.IsFalse(computer.Cpu.IsAtInstructionBoundary);
        computer.Tick();
        Assert.IsFalse(computer.Cpu.IsAtInstructionBoundary);
    }
}
