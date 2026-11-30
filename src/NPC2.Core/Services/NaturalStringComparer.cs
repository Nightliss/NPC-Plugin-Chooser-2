using System.Globalization;

namespace NPC2.Core.Services;

public sealed class NaturalStringComparer : IComparer<string?>
{
    public static readonly NaturalStringComparer Instance = new();

    private static readonly CompareInfo Linguistic = CultureInfo.InvariantCulture.CompareInfo;

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0;
        int j = 0;
        int zeroTieBreak = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                int startX = i;
                int startY = j;
                while (i < x.Length && char.IsAsciiDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && char.IsAsciiDigit(y[j]))
                {
                    j++;
                }

                ReadOnlySpan<char> runX = x.AsSpan(startX, i - startX);
                ReadOnlySpan<char> runY = y.AsSpan(startY, j - startY);
                ReadOnlySpan<char> numX = runX.TrimStart('0');
                ReadOnlySpan<char> numY = runY.TrimStart('0');
                int byLength = numX.Length.CompareTo(numY.Length);
                if (byLength != 0)
                {
                    return byLength;
                }

                int byDigits = numX.SequenceCompareTo(numY);
                if (byDigits != 0)
                {
                    return byDigits;
                }

                if (zeroTieBreak == 0)
                {
                    zeroTieBreak = runX.Length.CompareTo(runY.Length);
                }

                continue;
            }

            int endX = i;
            int endY = j;
            bool digitX = char.IsAsciiDigit(x[i]);
            bool digitY = char.IsAsciiDigit(y[j]);
            while (endX < x.Length && char.IsAsciiDigit(x[endX]) == digitX)
            {
                endX++;
            }

            while (endY < y.Length && char.IsAsciiDigit(y[endY]) == digitY)
            {
                endY++;
            }

            int byText = Linguistic.Compare(x.AsSpan(i, endX - i), y.AsSpan(j, endY - j), CompareOptions.IgnoreCase);
            if (byText != 0)
            {
                return byText;
            }

            i = endX;
            j = endY;
        }

        int byRemaining = (x.Length - i).CompareTo(y.Length - j);
        return byRemaining != 0 ? byRemaining : zeroTieBreak;
    }
}
