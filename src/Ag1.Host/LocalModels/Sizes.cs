using System.Globalization;

namespace Ag1.Host.LocalModels;

/// <summary>Sizes as Windows shows them: in units of 1,024, named GB and MB, one decimal under 100 unless it is 0.</summary>
internal static class Sizes
{
    private const double Gibibyte = 1024.0 * 1024 * 1024;
    private const double Mebibyte = 1024.0 * 1024;

    /// <summary><paramref name="bytes"/> as words: <c>9.8 GB</c>, <c>16 GB</c>, <c>512 MB</c>, <c>120 GB</c>.</summary>
    public static string Words(long bytes)
    {
        if (bytes >= Gibibyte)
        {
            double gb = bytes / Gibibyte;
            return Trim(gb.ToString(gb >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture)) + " GB";
        }

        double mb = Math.Max(0, bytes / Mebibyte);
        return Trim(mb.ToString(mb >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture)) + " MB";
    }

    private static string Trim(string number) => number.EndsWith(".0", StringComparison.Ordinal) ? number[..^2] : number;
}
