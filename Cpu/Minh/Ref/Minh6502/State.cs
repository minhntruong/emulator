namespace Minh6502;

// Every state of the processor. A state lasts exactly one clock cycle and makes exactly one bus
// access, so the path taken through these states is the instruction's timing. The comments
// give the bus access: R or W, and the address.
//
// States marked (last) end an instruction. They lead to Fetch, or to InterruptFetch if an
// interrupt was sampled.
//
// The order matters: the CPU tells groups of states apart by range.
public enum State : byte
{
    // ---- Instruction fetch ----
    Fetch,              // R PC      The opcode. The next state depends on it.

    // ---- Instructions without an address ----
    Implied,            // R PC      (last) The byte is ignored; also the accumulator shifts
    Immediate,          // R PC      (last) The byte is the operand

    // ---- Effective address ----
    ZeroPageAddress,    // R PC      The address
    ZeroPageIndex,      // R address Ignored, while the index is added
    AbsoluteLow,        // R PC      Low byte of the address
    AbsoluteHigh,       // R PC      High byte; an index is added to the low byte only
    PointerAddress,     // R PC      Zero page address of the pointer, for (zp,X) and (zp),Y
    PointerIndex,       // R pointer Ignored, while X is added; (zp,X) only
    PointerLow,         // R pointer     Low byte of the address
    PointerHigh,        // R pointer + 1 High byte; Y is added to the low byte only
    FixAddress,         // R address Ignored, while the high byte is corrected. Reads that do not cross a page skip this.

    // ---- Memory operand ----
    ReadOperand,        // R address (last)
    WriteOperand,       // W address (last)
    ModifyRead,         // R address
    ModifyWriteOld,     // W address The unmodified value, while the ALU works out the new one
    ModifyWriteNew,     // W address (last)

    // ---- Branches ----
    BranchOffset,       // R PC      (last, if not taken)
    BranchTaken,        // R PC      (last, if the target is in the same page) Ignored
    BranchFixPage,      // R PC with the high byte not corrected yet (last)

    // ---- JMP ----
    JumpLow,            // R PC
    JumpHigh,           // R PC      (last)
    JumpPointerLow,     // R PC
    JumpPointerHigh,    // R PC
    JumpIndirectLow,    // R pointer
    JumpIndirectHigh,   // R pointer + 1, without a carry into the high byte (last)

    // ---- JSR ----
    JsrLow,             // R PC
    JsrStack,           // R stack   Ignored
    JsrPushHigh,        // W stack
    JsrPushLow,         // W stack
    JsrHigh,            // R PC      (last)

    // ---- RTS ----
    RtsOperand,         // R PC      Ignored
    RtsStack,           // R stack   Ignored, while S is incremented
    RtsPullLow,         // R stack
    RtsPullHigh,        // R stack
    RtsIncrement,       // R PC      (last) Ignored, while PC is incremented

    // ---- RTI ----
    RtiOperand,         // R PC      Ignored
    RtiStack,           // R stack   Ignored, while S is incremented
    RtiPullStatus,      // R stack
    RtiPullLow,         // R stack
    RtiPullHigh,        // R stack   (last)

    // ---- PHA, PHP, PLA, PLP ----
    PushOperand,        // R PC      Ignored
    Push,               // W stack   (last)
    PullOperand,        // R PC      Ignored
    PullStack,          // R stack   Ignored, while S is incremented
    Pull,               // R stack   (last)

    // ---- BRK ----
    BrkPadding,         // R PC      Ignored, but PC is incremented
    BrkPushHigh,        // W stack
    BrkPushLow,         // W stack
    BrkPushStatus,      // W stack   B is 1. Then on to one of the vectors.

    // ---- IRQ and NMI ----
    InterruptFetch,     // R PC      An opcode fetch whose result is thrown away
    InterruptOperand,   // R PC      Ignored
    InterruptPushHigh,  // W stack
    InterruptPushLow,   // W stack
    InterruptPushStatus,// W stack   B is 0. Then on to one of the vectors.

    // ---- Vectors ----
    // No interrupt is sampled here, so a handler's first instruction always runs.
    IrqVectorLow,       // R $FFFE   Also for BRK
    IrqVectorHigh,      // R $FFFF
    NmiVectorLow,       // R $FFFA
    NmiVectorHigh,      // R $FFFB
    ResetVectorLow,     // R $FFFC
    ResetVectorHigh,    // R $FFFD

    // ---- Reset ----
    ResetFetch,         // R PC      Ignored
    ResetOperand,       // R PC      Ignored
    ResetStackHigh,     // R stack   The pushes of an interrupt, but with writing disabled
    ResetStackLow,      // R stack
    ResetStackStatus,   // R stack

    // ---- JAM ----
    JamOperand,         // R PC      Ignored
    Jammed,             // R $FFFF   Leads to itself; only Reset gets out
}
