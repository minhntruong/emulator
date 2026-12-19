namespace NesRef.Core;

public enum Mirroring
{
    Horizontal,
    Vertical,
    SingleLower,
    SingleUpper,
    FourScreen,
}

// iNES / NES 2.0 image.
public sealed class Cartridge
{
    public required byte[] Prg { get; init; }
    public required byte[] Chr { get; init; }
    public required bool ChrIsRam { get; init; }
    public required int MapperId { get; init; }
    public required int SubMapper { get; init; }
    public required Mirroring Mirroring { get; init; }
    public required bool HasBattery { get; init; }
    public required int PrgRamSize { get; init; }
    public byte[]? Trainer { get; init; }

    public static Cartridge Load(string path) => Parse(File.ReadAllBytes(path));

    public static Cartridge Parse(byte[] data)
    {
        if (data.Length < 16 || data[0] != 'N' || data[1] != 'E' || data[2] != 'S' || data[3] != 0x1A)
            throw new InvalidDataException("Not an iNES file (missing NES<EOF> header).");

        byte flags6 = data[6];
        byte flags7 = data[7];
        bool nes2 = (flags7 & 0x0C) == 0x08;

        int mapper = (flags6 >> 4);
        int subMapper = 0;
        int prgSize, chrSize;
        int prgRamSize = 0x2000;
        int chrRamSize = 0x2000;

        if (nes2)
        {
            mapper |= (flags7 & 0xF0) | ((data[8] & 0x0F) << 8);
            subMapper = data[8] >> 4;
            prgSize = RomSize(data[4], data[9] & 0x0F, 0x4000);
            chrSize = RomSize(data[5], data[9] >> 4, 0x2000);

            int prgRamShift = Math.Max(data[10] & 0x0F, data[10] >> 4);
            if (prgRamShift > 0)
                prgRamSize = Math.Max(0x2000, 64 << prgRamShift);

            int chrRamShift = Math.Max(data[11] & 0x0F, data[11] >> 4);
            if (chrRamShift > 0)
                chrRamSize = Math.Max(0x2000, 64 << chrRamShift);
        }
        else
        {
            // Old "DiskDude!"-style dumps put garbage in bytes 7-15; only trust flags7 if the tail is clean.
            bool dirty = data[12] != 0 || data[13] != 0 || data[14] != 0 || data[15] != 0;
            if (!dirty)
                mapper |= flags7 & 0xF0;
            prgSize = data[4] * 0x4000;
            chrSize = data[5] * 0x2000;
        }

        int offset = 16;
        byte[]? trainer = null;
        if ((flags6 & 0x04) != 0)
        {
            trainer = data.AsSpan(offset, 512).ToArray();
            offset += 512;
        }

        if (prgSize == 0 || offset + prgSize > data.Length)
            throw new InvalidDataException("PRG ROM size in header does not match the file.");

        byte[] prg = data.AsSpan(offset, prgSize).ToArray();
        offset += prgSize;

        bool chrIsRam = chrSize == 0;
        byte[] chr;
        if (chrIsRam)
        {
            chr = new byte[chrRamSize];
        }
        else
        {
            chrSize = Math.Min(chrSize, data.Length - offset);
            chr = data.AsSpan(offset, chrSize).ToArray();
        }

        Mirroring mirroring = (flags6 & 0x08) != 0 ? Mirroring.FourScreen
            : (flags6 & 0x01) != 0 ? Mirroring.Vertical
            : Mirroring.Horizontal;

        return new Cartridge
        {
            Prg = prg,
            Chr = chr,
            ChrIsRam = chrIsRam,
            MapperId = mapper,
            SubMapper = subMapper,
            Mirroring = mirroring,
            HasBattery = (flags6 & 0x02) != 0,
            PrgRamSize = prgRamSize,
            Trainer = trainer,
        };
    }

    static int RomSize(int lsb, int msb, int unit)
    {
        if (msb == 0x0F)
        {
            // Exponent-multiplier notation.
            int exp = lsb >> 2;
            int mul = (lsb & 3) * 2 + 1;
            return (1 << exp) * mul;
        }
        return ((msb << 8) | lsb) * unit;
    }
}
