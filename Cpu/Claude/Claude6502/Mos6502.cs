namespace Claude6502;

/// <summary>The original NMOS 6502, with decimal mode and all undocumented opcodes.</summary>
public sealed class Mos6502(IBus bus) : NmosCpu(bus);
