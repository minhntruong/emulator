using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;

namespace PetEmulator;

/// <summary>
/// Adapts a real (host) keyboard to the PET's keyboard matrix (<see cref="PetKeyboard"/>),
/// so pressing keys on the machine you're running the emulator on presses the corresponding
/// keys on the emulated PET. This targets the original PET "graphics" keyboard layout
/// (10 columns x 8 rows); only the common alphanumeric/punctuation/control keys are mapped -
/// PET-specific keys with no modern equivalent (the graphics/CBM shifted symbols, RVS, etc.)
/// are intentionally left unmapped.
/// </summary>
public sealed class KeyboardAdapter
{
    // column, row for each host key, per the PET graphics-keyboard matrix.
    private static readonly Dictionary<Keys, (int Column, int Row)> Map = new()
    {
        // Row of digits
        [Keys.D1] = (0, 3), [Keys.D2] = (0, 0), [Keys.D3] = (1, 3), [Keys.D4] = (1, 0),
        [Keys.D5] = (2, 3), [Keys.D6] = (2, 0), [Keys.D7] = (3, 3), [Keys.D8] = (3, 0),
        [Keys.D9] = (4, 3), [Keys.D0] = (4, 0),

        // Letters
        [Keys.Q] = (5, 6), [Keys.W] = (1, 1), [Keys.E] = (1, 5), [Keys.R] = (2, 2),
        [Keys.T] = (2, 6), [Keys.Y] = (3, 1), [Keys.U] = (3, 5), [Keys.I] = (4, 2),
        [Keys.O] = (4, 6), [Keys.P] = (5, 1),
        [Keys.A] = (0, 5), [Keys.S] = (1, 2), [Keys.D] = (1, 6), [Keys.F] = (2, 1),
        [Keys.G] = (2, 5), [Keys.H] = (3, 2), [Keys.J] = (3, 6), [Keys.K] = (4, 1),
        [Keys.L] = (4, 5),
        [Keys.Z] = (0, 6), [Keys.X] = (1, 7), [Keys.C] = (1, 4), [Keys.V] = (2, 7),
        [Keys.B] = (2, 4), [Keys.N] = (3, 7), [Keys.M] = (3, 4), [Keys.OemComma] = (4, 7),
        [Keys.OemPeriod] = (4, 4), [Keys.OemQuestion] = (5, 7),

        // Control / whitespace / editing
        [Keys.Space] = (5, 4),
        [Keys.Enter] = (6, 3),
        [Keys.Back] = (6, 0),           // INST/DEL
        [Keys.LeftShift] = (6, 1),
        [Keys.RightShift] = (6, 6),
        [Keys.Up] = (6, 5),             // CRSR up/down (shifted = up)
        [Keys.Down] = (6, 5),
        [Keys.Left] = (9, 2),           // CRSR left/right (shifted = left)
        [Keys.Right] = (9, 2),
        [Keys.Escape] = (8, 1),         // RUN/STOP
        [Keys.Home] = (5, 5),           // CLR/HOME
        [Keys.OemMinus] = (5, 3),
        [Keys.OemPlus] = (5, 0),
        [Keys.OemOpenBrackets] = (6, 2),
        [Keys.OemCloseBrackets] = (6, 4),
        [Keys.OemSemicolon] = (5, 2),
        [Keys.OemQuotes] = (6, 7),
        [Keys.OemBackslash] = (9, 1),
    };

    private KeyboardState _previous;

    /// <summary>Call once per frame; applies any newly pressed/released host keys to <paramref name="keyboard"/>.</summary>
    public void Update(PetKeyboard keyboard, KeyboardState current)
    {
        foreach (var (hostKey, position) in Map)
        {
            bool wasDown = _previous.IsKeyDown(hostKey);
            bool isDown = current.IsKeyDown(hostKey);
            if (wasDown != isDown)
                keyboard.SetKey(position.Column, position.Row, isDown);
        }

        _previous = current;
    }
}
