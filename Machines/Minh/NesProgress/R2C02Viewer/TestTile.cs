namespace R2C02Viewer;

// A face in the middle of the screen, to test the background
internal static class TestTile
{
    // 8 KB of tile shapes. Only tile 1 has one; tile 0 is blank.
    public static byte[] Chr()
    {
        byte[] tile1 =
        [
            // Low bit of each pixel
            0b00111100, // ..####..
            0b01000010, // .#....#.
            0b10100101, // #.#..#.#
            0b10000001, // #......#
            0b10100101, // #.#..#.#
            0b10011001, // #..##..#
            0b01000010, // .#....#.
            0b00111100, // ..####..

            // High bit of each pixel
            0, 0, 0, 0, 0, 0, 0, 0
        ];

        var chr = new byte[0x2000];
        tile1.CopyTo(chr, 1 * 16);
        return chr;
    }

    // Tile 1 at row 15, column 16, and tile 0 everywhere else
    public static byte[] Nametable()
    {
        var nametable = new byte[2048];
        nametable[15 * 32 + 16] = 1;
        return nametable;
    }
}
