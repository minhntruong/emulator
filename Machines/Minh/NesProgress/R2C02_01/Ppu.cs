namespace R2C02_01;

// Just enough of a 2C02 to output a picture: it counts dots and scanlines, and every visible
// pixel is the backdrop color. This is what the real chip shows when both the background and
// the sprites are turned off.
//
// It has its palette memory, but no registers, VBlank flag or NMI yet.
public class Ppu
{
    public const int Width = 256;
    public const int Height = 240;

    public const int DotsPerScanline = 341;
    public const int ScanlinesPerFrame = 262;

    protected const byte Black = 0x0F;

    // Where the beam is: the dot that the last Tick put out.
    // It starts on the last dot of a frame, so the first Tick begins a new one.
    public int Scanline { get; private set; } = ScanlinesPerFrame - 1;
    public int Dot { get; private set; } = DotsPerScanline - 1;

    // Dot 0 is idle, so the 256 pixels of a line are dots 1-256.
    public bool IsVisible => Scanline < Height && Dot is >= 1 and <= Width;

    // The color shown where nothing else is drawn
    public byte Backdrop => _palette[0];

    // The color code of the current dot. Outside the picture the output is black.
    public byte Color => IsVisible ? Backdrop : Black;

    // Runs one dot. The CPU runs one cycle for every three of these.
    public void Tick()
    {
        if (++Dot < DotsPerScanline) return;
        Dot = 0;

        if (++Scanline < ScanlinesPerFrame) return;
        Scanline = 0;
    }

    // ---- Palette memory, $3F00-$3F1F ----
    //
    //   $3F00        backdrop
    //   $3F01-$3F0F  background palettes 0-3
    //   $3F10-$3F1F  sprite palettes 0-3
    //
    // Each entry is a 6-bit color code ($00-$3F). At power-on the real chip holds unpredictable
    // values; here the backdrop is red ($16) and the rest are $00.
    protected readonly byte[] _palette = [0x16, .. new byte[31]];

}
