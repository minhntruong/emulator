using System;
using System.Collections.Generic;
using System.Text;

namespace Nes;

public sealed partial class Machine
{
    private bool HandleStep()
    {
        switch (Clock.ConsumeStep())
        {
            case StepMode.SingleCpuCycle:
                ExecuteSingleCpuCycleStep();
                return true;

            case StepMode.SingleInstruction:
                ExecuteSingleInstructionStep();
                return true;

            case StepMode.SinglePpuDot:
                ExecuteSinglePpuDotStep();
                return true;

            case StepMode.SingleScanline:
                ExecuteSingleScanlineStep();
                return true;

            case StepMode.SingleFrame:
                ExecuteSingleFrameStep();
                return true;
        }
        return false;
    }

    private void ExecuteSingleCpuCycleStep()
    {
        ExecuteCpuCycleCore();
        _hasSteppedOnce = true;
    }

    // The longest instruction is 8 cycles, and an STA $4014 also runs the DMA it starts,
    // during which the DMC DMA may fetch twice
    private const int MaxCyclesPerInstructionStep = 16 + OamDma.MaxCycles + 2 * DmcDma.MaxCycles;

    private void ExecuteSingleInstructionStep()
    {
        int cyclesStepped = 0;

        // Step at least once so we advance past the current cycle/state
        do
        {
            ExecuteCpuCycleCore();
            cyclesStepped++;
            _hasSteppedOnce = true;
        }
        while (!IsAtInstructionBoundary() && cyclesStepped < MaxCyclesPerInstructionStep);
    }

    private bool IsAtInstructionBoundary()
    {
        // True when the CPU has completed the previous instruction and its next cycle
        // fetches an opcode. During a DMA the CPU waits at that point, so the step goes on.
        return Cpu.AtInstructionBoundary && !OamDma.Active && !DmcDma.HoldsCpu;
    }

    private const int DotsPerScanline = 341;
    private const int ScanlinesPerFrame = 262;

    private void ExecuteSinglePpuDotStep()
    {
        for (int i = 0; i < Clock.PpuDivisor; i++)
        {
            StepOneMasterTick();
        }
    }

    private void ExecuteSingleScanlineStep()
    {
        int startScanline = Ppu.Scanline;
        int dots = 0;

        do
        {
            ExecuteSinglePpuDotStep();
            dots++;
        } while (Ppu.Scanline == startScanline && dots < DotsPerScanline);
    }

    private void ExecuteSingleFrameStep()
    {
        const int maxDots = DotsPerScanline * ScanlinesPerFrame;
        int dots = 0;

        // Whole dots, so a step that starts on (241, 1) leaves it before the first check
        do
        {
            ExecuteSinglePpuDotStep();
            dots++;
        }
        while (!(Ppu.Scanline == 241 && Ppu.Dot == 1) && dots < maxDots);
    }

    private void StepOneMasterTick()
    {
        _masterTicks++;

        // PPU runs at 1/4 of the 21.477272 MHz master clock
        if (_masterTicks % Clock.PpuDivisor == 0)
        {
            Ppu.TickDot();
        }

        // CPU runs at 1/12 of the 21.477272 MHz master clock (every 3 PPU dots)
        if (_masterTicks % Clock.CpuDivisor == 0)
        {
            ClockCpuCycle();
        }
    }


}
