using System.Globalization;

namespace NPC2.Core.Models;

public readonly record struct RgbaColor(byte A, byte R, byte G, byte B)
{
    public static RgbaColor FromRgb(byte r, byte g, byte b) => new(255, r, g, b);
    public static RgbaColor FromArgb(byte a, byte r, byte g, byte b) => new(a, r, g, b);

    public static RgbaColor Red => FromRgb(255, 0, 0);
    public static RgbaColor White => FromRgb(255, 255, 255);
    public static RgbaColor Blue => FromRgb(0, 0, 255);

    public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    public static RgbaColor Parse(string text)
    {
        string hex = text.Trim().TrimStart('#');
        if (hex.Length == 6)
        {
            hex = "FF" + hex;
        }

        if (hex.Length != 8)
        {
            throw new FormatException($"Not a #AARRGGBB color: '{text}'");
        }

        uint v = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
}
