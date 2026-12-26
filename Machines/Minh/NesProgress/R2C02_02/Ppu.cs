namespace R2C02_02;

// A 2C02 that can draw a background: a 32x30 grid of 8x8 tiles.
//
// It looks up each pixel directly. The real chip fetches a tile ahead and shifts its pixels out.
// There are no registers, scrolling or attributes yet, so every tile uses background palette 0.
public class Ppu
{
    public const int Width = 256;
    public const int Height = 240;

    public const int DotsPerScanline = 341;
    public const int ScanlinesPerFrame = 262;

    private const byte Black = 0x0F;

    // Both are outside the chip, on the PPU's own bus
    private readonly byte[] _chr;        // $0000-$1FFF: tile shapes, 16 bytes each
    private readonly byte[] _nametable;  // $2000-$23BF: which tile is at each place in the grid

    // ---- Palette memory, $3F00-$3F1F ----
    //
    //   $3F00        backdrop
    //   $3F01-$3F0F  background palettes 0-3
    //   $3F10-$3F1F  sprite palettes 0-3
    //
    // Each entry is a 6-bit color code ($00-$3F). A program would write these through $2006 and
    // $2007; here the backdrop is black ($0F), color 1 is white ($30) and the rest are $00.
    private readonly byte[] _palette = [0x0F, 0x30, .. new byte[30]];

    public Ppu(byte[] chr, byte[] nametable)
    {
        _chr = chr;
        _nametable = nametable;
    }

    // Where the beam is: the dot that the last Tick put out.
    // It starts on the last dot of a frame, so the first Tick begins a new one.
    public int Scanline { get; private set; } = ScanlinesPerFrame - 1;
    public int Dot { get; private set; } = DotsPerScanline - 1;

    // Dot 0 is idle, so the 256 pixels of a line are dots 1-256.
    public bool IsVisible => Scanline < Height && Dot is >= 1 and <= Width;

    // The color code of the current dot. Outside the picture the output is black.
    public byte Color { get; private set; } = Black;

    // Runs one dot. The CPU runs one cycle for every three of these.
    public void Tick()
    {
        Dot++;
        if (Dot == DotsPerScanline)
        {
            Dot = 0;
            Scanline++;
            if (Scanline == ScanlinesPerFrame) Scanline = 0;
        }

        if (IsVisible == false)
        {
            Color = Black;
            return;
        }

        var colorIndex = BackgroundPixel(Dot - 1, Scanline);
        Color = _palette[colorIndex];
    }

    // The color number (0-3) of the background at a place on the screen
    private int BackgroundPixel(int x, int y)
    {
        // The nametable is a 32x30 grid of tiles, each 8x8 pixels. The tile at (0,0) is in the top-left corner.
        // Represent here as a 1D array of 960 bytes
        int tile = _nametable[y / 8 * 32 + x / 8];  // tile is value 0-255

        // A tile is 8 bytes of low bits, then 8 bytes of high bits, low + high bits per pixel = 4 colors
        int tileRow = y % 8; // 0-7, from the top of the tile
        int address = tile * 16 + tileRow; // where that row is in CHR; 16 is bytes per tile
        int low = _chr[address];
        int high = _chr[address + 8];

        // The leftmost pixel is bit 7
        int bit = 7 - x % 8; // Which bit does x represent within the 8-bits tiles. 7 is leftmost, 0 is rightmost.
        int lowBit = (low >> bit) & 1;
        int highBit = (high >> bit) & 1;

        // The high bit is worth 2 and the low bit is worth 1
        return highBit * 2 + lowBit;
    }
}
