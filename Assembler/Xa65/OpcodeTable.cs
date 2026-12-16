using Nmos6502;

namespace Xa65;

/// <summary>
/// Describes a single opcode entry: the machine code byte and the
/// instruction length in bytes (opcode + operand bytes).
/// </summary>
public readonly record struct OpcodeEntry(byte Opcode, int Length);

/// <summary>
/// Lookup table mapping mnemonic + addressing mode to the NMOS 6502 opcode.
/// Built directly from the authoritative <see cref="Nmos6502.Opcodes"/> table
/// (documented opcodes only) so the assembler and the CPU emulator always
/// agree on the instruction set.
/// </summary>
public static class OpcodeTable
{
    private static readonly Dictionary<string, Dictionary<AddressingMode, OpcodeEntry>> Table = Build();

    public static bool TryGetOpcode(string mnemonic, AddressingMode mode, out OpcodeEntry entry)
    {
        if (Table.TryGetValue(mnemonic, out var modes) && modes.TryGetValue(mode, out entry))
        {
            return true;
        }

        entry = default;
        return false;
    }

    public static bool IsKnownMnemonic(string mnemonic) => Table.ContainsKey(mnemonic);

    public static IReadOnlyCollection<AddressingMode> GetSupportedModes(string mnemonic)
    {
        return Table.TryGetValue(mnemonic, out var modes) ? modes.Keys : Array.Empty<AddressingMode>();
    }

    private static Dictionary<string, Dictionary<AddressingMode, OpcodeEntry>> Build()
    {
        var table = new Dictionary<string, Dictionary<AddressingMode, OpcodeEntry>>(StringComparer.OrdinalIgnoreCase);

        foreach (Opcode opcode in Opcodes.Table)
        {
            if (!opcode.Documented)
            {
                // The minimal assembler only emits well-defined, documented instructions.
                continue;
            }

            string mnemonic = opcode.Mnemonic.ToString();
            if (!table.TryGetValue(mnemonic, out var modes))
            {
                modes = [];
                table[mnemonic] = modes;
            }

            modes[opcode.Mode] = new OpcodeEntry(opcode.Code, opcode.Length);
        }

        return table;
    }
}
