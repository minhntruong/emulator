namespace PetEmulator;

/// <summary>
/// Emulates the PET's keyboard matrix (graphics keyboard layout: 10 columns x 8 rows) and
/// how it is wired to PIA1: the Kernal selects one column at a time by writing its index
/// (0-9, binary, not one-hot) to PIA1 Port A ($E810), then reads PIA1 Port B ($E812) to get
/// that column's 8 row bits. A bit reads 0 if the corresponding key is held down, 1 otherwise
/// (the matrix lines are pulled up and grounded by a closed key switch).
/// </summary>
public sealed class PetKeyboard
{
    public const int Columns = 10;
    public const int Rows = 8;

    // _down[column] has bit `row` set when that key is currently held down.
    private readonly byte[] _down = new byte[Columns];

    /// <summary>Marks a matrix position as pressed/released. Out-of-range positions are ignored.</summary>
    public void SetKey(int column, int row, bool pressed)
    {
        if (column < 0 || column >= Columns || row < 0 || row >= Rows) return;
        if (pressed) _down[column] |= (byte)(1 << row);
        else _down[column] &= (byte)~(1 << row);
    }

    public void ReleaseAll()
    {
        for (int c = 0; c < Columns; c++) _down[c] = 0;
    }

    /// <summary>Row bits (active-low) for the column currently selected via PIA1 Port A.
    /// Pass the raw value written to Port A; only the low 4 bits (0-9) select a column, higher
    /// values (as written when Port A is configured all-output with no column selected) read
    /// back as "nothing pressed".</summary>
    public byte ReadColumn(int selectedColumn)
    {
        if (selectedColumn < 0 || selectedColumn >= Columns) return 0xFF;
        return (byte)~_down[selectedColumn];
    }
}
