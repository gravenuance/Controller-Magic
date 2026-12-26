namespace ControllerMagic;

// Display is what the wheel shows and what a US layout types; the default entry is an empty slot.
internal readonly record struct KeyEntry(VirtualKey Key, char Display, bool HasMod = false);

// The keyboard wheel's keys, by layer, sector (0 is up, then anticlockwise) and ring (0 is innermost).
internal static class Daisywheel
{
    public static readonly KeyEntry[,,] Layout =
    {
        {
            {
                new KeyEntry(VirtualKey.E, 'e'),
                new KeyEntry(VirtualKey.H, 'h'),
                new KeyEntry(VirtualKey.G, 'g'),
                new KeyEntry(VirtualKey.Q, 'q'),
            },

            {
                new KeyEntry(VirtualKey.T, 't'),
                new KeyEntry(VirtualKey.D, 'd'),
                new KeyEntry(VirtualKey.Y, 'y'),
                new KeyEntry(VirtualKey.Z, 'z'),
            },

            {
                new KeyEntry(VirtualKey.A, 'a'),
                new KeyEntry(VirtualKey.L, 'l'),
                new KeyEntry(VirtualKey.W, 'w'),
                default,
            },
            {
                new KeyEntry(VirtualKey.O, 'o'),
                new KeyEntry(VirtualKey.C, 'c'),
                new KeyEntry(VirtualKey.B, 'b'),
                default,
            },
            {
                new KeyEntry(VirtualKey.I, 'i'),
                new KeyEntry(VirtualKey.U, 'u'),
                new KeyEntry(VirtualKey.V, 'v'),
                default,
            },
            {
                new KeyEntry(VirtualKey.N, 'n'),
                new KeyEntry(VirtualKey.M, 'm'),
                new KeyEntry(VirtualKey.K, 'k'),
                default,
            },
            {
                new KeyEntry(VirtualKey.S, 's'),
                new KeyEntry(VirtualKey.P, 'p'),
                new KeyEntry(VirtualKey.J, 'j'),
                default,
            },
            {
                new KeyEntry(VirtualKey.R, 'r'),
                new KeyEntry(VirtualKey.F, 'f'),
                new KeyEntry(VirtualKey.X, 'x'),
                default,
            },
        },
        {
            {
                new KeyEntry(VirtualKey.D1, '1'),
                new KeyEntry(VirtualKey.D9, '9'),
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.D2, '2'),
                new KeyEntry(VirtualKey.D0, '0'),
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.D3, '3'),
                default,
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.D4, '4'),
                default,
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.D5, '5'),
                default,
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.D6, '6'),
                default,
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.D7, '7'),
                default,
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.D8, '8'),
                default,
                default,
                default,
            },
        },
        {
            {
                new KeyEntry(VirtualKey.Period, '.'),
                new KeyEntry(VirtualKey.Comma, ','),
                new KeyEntry(VirtualKey.Slash, '?', true), // Shift+'/' for ? on US
                default,
            },
            {
                new KeyEntry(VirtualKey.D1, '!', true), // Shift+1
                new KeyEntry(VirtualKey.D2, '@', true), // Shift+2
                new KeyEntry(VirtualKey.D3, '#', true), // Shift+3
                default,
            },
            {
                new KeyEntry(VirtualKey.Minus, '-'),
                new KeyEntry(VirtualKey.Minus, '_', true), // with Shift
                new KeyEntry(VirtualKey.EqualsSign, '+', true), // Shift+'='
                default,
            },
            {
                new KeyEntry(VirtualKey.EqualsSign, '='),
                new KeyEntry(VirtualKey.D7, '&', true), // Shift+7
                new KeyEntry(VirtualKey.D8, '*', true), // Shift+8
                default,
            },
            {
                new KeyEntry(VirtualKey.Quote, '\''),
                new KeyEntry(VirtualKey.Quote, '"', true),
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.Semicolon, ';'),
                new KeyEntry(VirtualKey.Semicolon, ':', true),
                default,
                default,
            },
            {
                new KeyEntry(VirtualKey.D9, '(', true), // Shift+9
                new KeyEntry(VirtualKey.D0, ')', true), // Shift+0
                new KeyEntry(VirtualKey.LeftBracket, '['),
                default,
            },
            {
                new KeyEntry(VirtualKey.RightBracket, ']'),
                new KeyEntry(VirtualKey.Backslash, '\\'),
                new KeyEntry(VirtualKey.Backquote, '`'),
                default,
            },
        }
    };
}
