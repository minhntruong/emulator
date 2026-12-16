namespace Xa65;

/// <summary>
/// A reference to an external (not-yet-resolved) symbol that must be
/// patched into the module's byte stream once the symbol's address is
/// known, typically by the <see cref="Linker"/>.
/// </summary>
public sealed class Relocation
{
    /// <summary>Offset within <see cref="ObjectModule.Bytes"/> of the first byte to patch.</summary>
    public required int Offset { get; init; }

    /// <summary>Name of the symbol whose address should be written at <see cref="Offset"/>.</summary>
    public required string SymbolName { get; init; }

    /// <summary>Number of bytes to patch: 1 (low byte / zero page) or 2 (absolute, little-endian).</summary>
    public required int Size { get; init; }

    /// <summary>True if this is a branch-relative 8-bit offset rather than an absolute address.</summary>
    public bool IsRelative { get; init; }
}

/// <summary>
/// The result of assembling a single source file: the raw bytes, the
/// address the code was assembled to start at, any symbols exported for
/// other modules, and any unresolved external references left for the
/// linker to patch.
/// </summary>
public sealed class ObjectModule
{
    /// <summary>The address the first byte of <see cref="Bytes"/> is located at.</summary>
    public required int OriginAddress { get; init; }

    public required byte[] Bytes { get; init; }

    /// <summary>Symbols declared with <c>.global</c>/<c>.export</c>, available to other modules.</summary>
    public required IReadOnlyDictionary<string, int> ExportedSymbols { get; init; }

    /// <summary>All labels defined in this module (exported or not), useful for listings/tests.</summary>
    public required IReadOnlyDictionary<string, int> AllSymbols { get; init; }

    /// <summary>Unresolved references to symbols declared with <c>.extern</c> in other modules.</summary>
    public required IReadOnlyList<Relocation> Relocations { get; init; }
}
