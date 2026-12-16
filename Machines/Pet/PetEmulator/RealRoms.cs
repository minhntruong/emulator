using System;
using System.IO;
using System.Reflection;

namespace PetEmulator;

/// <summary>
/// Loads the real Commodore PET BASIC-2 ROM set (user-supplied, legally owned dumps),
/// embedded as resources: the BASIC ROM split across $C000/$D000 (4K + 4K), the
/// non-business Editor ROM at $E000 (2K), and the Kernal ROM at $F000 (4K). This is the
/// original (non-CRTC) PET 2001/3000 ROM set: real hardware had no CRTC chip, generating
/// video with fixed-frequency discrete logic instead, which is why <see cref="PetBus"/>
/// does not map CRTC registers for the CPU to see; the CRTC part in this solution is only
/// used internally to raster the screen-RAM contents for display.
/// </summary>
public static class RealRoms
{
    public const ushort BasicBase = 0xC000;
    public const int BasicSize = 0x1000;   // 4 KB at $C000

    public const ushort BasicHighBase = 0xD000;
    public const int BasicHighSize = 0x1000;  // 4 KB companion chip at $D000

    public const ushort EditorBase = 0xE000;
    public const int EditorSize = 0x0800;  // 2 KB

    public const ushort KernalBase = 0xF000;
    public const int KernalSize = 0x1000;  // 4 KB

    public static byte[] Basic { get; } = Load("Roms.basic-2-c000.901465-01.bin", BasicSize);
    public static byte[] BasicHigh { get; } = Load("Roms.basic-2-d000.901465-02.bin", BasicHighSize);
    public static byte[] Editor { get; } = Load("Roms.edit-2-n.901447-24.bin", EditorSize);
    public static byte[] Kernal { get; } = Load("Roms.kernal-2.901465-03.bin", KernalSize);

    private static byte[] Load(string logicalName, int expectedSize)
    {
        var assembly = Assembly.GetExecutingAssembly();
        string resourceName = assembly.GetManifestResourceNames().Length > 0
            ? FindResource(assembly, logicalName)
            : throw new InvalidOperationException("No embedded resources found.");

        using Stream stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded ROM resource '{resourceName}' not found.");
        using var reader = new BinaryReader(stream);
        byte[] data = reader.ReadBytes((int)stream.Length);

        if (data.Length != expectedSize)
            throw new InvalidOperationException(
                $"ROM '{logicalName}' is {data.Length} bytes; expected {expectedSize}.");

        return data;
    }

    private static string FindResource(Assembly assembly, string suffix)
    {
        foreach (string name in assembly.GetManifestResourceNames())
            if (name.EndsWith(suffix, StringComparison.Ordinal))
                return name;
        throw new InvalidOperationException($"Embedded resource ending with '{suffix}' not found.");
    }
}
