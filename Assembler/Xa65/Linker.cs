namespace Xa65;

/// <summary>
/// Thrown when the linker cannot combine the given modules, e.g. due to
/// overlapping addresses, duplicate exported symbols, or unresolved
/// external references.
/// </summary>
public sealed class LinkerException(string message) : Exception(message);

/// <summary>
/// The result of linking one or more <see cref="ObjectModule"/> instances
/// into a single flat binary image.
/// </summary>
public sealed class LinkedProgram
{
    /// <summary>The address of the first byte of <see cref="Bytes"/>.</summary>
    public required int BaseAddress { get; init; }

    public required byte[] Bytes { get; init; }

    /// <summary>All exported symbols across the linked modules, by name.</summary>
    public required IReadOnlyDictionary<string, int> Symbols { get; init; }
}

/// <summary>
/// A minimal linker that merges the output of one or more <see cref="Assembler"/>
/// runs into a single contiguous binary, resolving references declared with
/// <c>.extern</c>/<c>.import</c> against symbols exported elsewhere with
/// <c>.global</c>/<c>.export</c>.
/// </summary>
public static class Linker
{
    public static LinkedProgram Link(IEnumerable<ObjectModule> modules, byte fillByte = 0)
    {
        List<ObjectModule> moduleList = modules.ToList();
        if (moduleList.Count == 0)
        {
            throw new LinkerException("No modules to link");
        }

        var globalSymbols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (ObjectModule module in moduleList)
        {
            foreach ((string name, int value) in module.ExportedSymbols)
            {
                if (globalSymbols.TryGetValue(name, out int existing) && existing != value)
                {
                    throw new LinkerException($"Duplicate exported symbol '{name}' with conflicting values");
                }

                globalSymbols[name] = value;
            }
        }

        int baseAddress = moduleList.Min(m => m.OriginAddress);
        int endAddress = moduleList.Max(m => m.OriginAddress + m.Bytes.Length);
        var image = new byte[endAddress - baseAddress];
        Array.Fill(image, fillByte);
        var occupied = new bool[image.Length];

        foreach (ObjectModule module in moduleList)
        {
            int offset = module.OriginAddress - baseAddress;
            for (int i = 0; i < module.Bytes.Length; i++)
            {
                if (occupied[offset + i])
                {
                    throw new LinkerException($"Modules overlap at address 0x{module.OriginAddress + i:X4}");
                }

                occupied[offset + i] = true;
                image[offset + i] = module.Bytes[i];
            }
        }

        foreach (ObjectModule module in moduleList)
        {
            foreach (Relocation relocation in module.Relocations)
            {
                if (!module.AllSymbols.TryGetValue(relocation.SymbolName, out int symbolValue) &&
                    !globalSymbols.TryGetValue(relocation.SymbolName, out symbolValue))
                {
                    throw new LinkerException($"Unresolved symbol '{relocation.SymbolName}' referenced at 0x{module.OriginAddress + relocation.Offset:X4}");
                }

                int patchOffset = module.OriginAddress - baseAddress + relocation.Offset;

                if (relocation.IsRelative)
                {
                    int instructionEnd = module.OriginAddress + relocation.Offset + 1;
                    int rel = symbolValue - instructionEnd;
                    if (rel is < -128 or > 127)
                    {
                        throw new LinkerException($"Branch target out of range for symbol '{relocation.SymbolName}'");
                    }

                    image[patchOffset] = unchecked((byte)rel);
                }
                else if (relocation.Size == 1)
                {
                    image[patchOffset] = (byte)(symbolValue & 0xFF);
                }
                else
                {
                    image[patchOffset] = (byte)(symbolValue & 0xFF);
                    image[patchOffset + 1] = (byte)((symbolValue >> 8) & 0xFF);
                }
            }
        }

        return new LinkedProgram
        {
            BaseAddress = baseAddress,
            Bytes = image,
            Symbols = globalSymbols,
        };
    }
}
