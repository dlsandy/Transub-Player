using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace TransubPlayer.Services;

/// <summary>
/// Mixes a 3D LUT toward identity at a given strength (0–100).
/// mpv/ffmpeg <c>lut3d</c> has no opacity, so we write a diluted .cube and apply that.
/// </summary>
internal static class LutStrengthCube
{
    /// <summary>
    /// Returns a cube path to feed mpv: original at 100%, null at 0%, else a cached diluted cube.
    /// </summary>
    public static string? Resolve(string? sourcePath, int strengthPercent)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return null;

        string full;
        try { full = Path.GetFullPath(sourcePath); }
        catch { return null; }
        if (!File.Exists(full))
            return null;

        var strength = Math.Clamp(strengthPercent, 0, 100);
        if (strength <= 0)
            return null;
        if (strength >= 100)
            return full;

        try
        {
            return EnsureDiluted(full, strength);
        }
        catch
        {
            // Fall back to full LUT rather than blanking the picture.
            return full;
        }
    }

    private static string EnsureDiluted(string sourceFullPath, int strength)
    {
        var info = new FileInfo(sourceFullPath);
        var key = HashKey(sourceFullPath, info.Length, info.LastWriteTimeUtc.Ticks, strength);
        var dir = Path.Combine(AppPaths.LutsDir, ".mix");
        Directory.CreateDirectory(dir);
        var outPath = Path.Combine(dir, key + ".cube");
        if (File.Exists(outPath) && new FileInfo(outPath).Length > 64)
            return outPath;

        WriteDiluted(sourceFullPath, outPath, strength / 100.0);
        return outPath;
    }

    private static string HashKey(string path, long length, long ticks, int strength)
    {
        var raw = path.ToLowerInvariant() + "|" + length + "|" + ticks + "|" + strength;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
    }

    private static void WriteDiluted(string sourcePath, string outPath, double t)
    {
        var lines = File.ReadAllLines(sourcePath);
        var size = 0;
        var dataStart = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line.StartsWith("TITLE", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("DOMAIN_", StringComparison.OrdinalIgnoreCase))
                continue;
            if (line.StartsWith("LUT_3D_SIZE", StringComparison.OrdinalIgnoreCase))
            {
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                    size = n;
                continue;
            }

            if (size > 0 && LooksLikeRgbSample(line))
            {
                dataStart = i;
                break;
            }
        }

        if (size < 2 || size > 128 || dataStart < 0)
            throw new InvalidDataException("Unsupported or empty .cube");

        var expected = size * size * size;
        var sb = new StringBuilder(expected * 24 + 128);
        sb.AppendLine("TITLE \"Transub Player / lut-mix-" + ((int)Math.Round(t * 100)).ToString(CultureInfo.InvariantCulture) + "\"");
        sb.AppendLine("LUT_3D_SIZE " + size.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("# Diluted mix toward identity");

        var inv = 1.0 / (size - 1);
        var index = 0;
        for (var i = dataStart; i < lines.Length && index < expected; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
                continue;
            if (!TryParse01(parts[0], out var lr)
                || !TryParse01(parts[1], out var lg)
                || !TryParse01(parts[2], out var lb))
                continue;

            // IRIDAS order: blue outer, green middle, red inner.
            var bi = index / (size * size);
            var rem = index % (size * size);
            var gi = rem / size;
            var ri = rem % size;
            var ir = ri * inv;
            var ig = gi * inv;
            var ib = bi * inv;

            var r = ir + (lr - ir) * t;
            var g = ig + (lg - ig) * t;
            var b = ib + (lb - ib) * t;
            sb.Append(Format(r)).Append(' ')
              .Append(Format(g)).Append(' ')
              .Append(Format(b)).AppendLine();
            index++;
        }

        if (index != expected)
            throw new InvalidDataException("Cube sample count mismatch");

        var tmp = outPath + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, outPath, overwrite: true);
    }

    private static bool LooksLikeRgbSample(string line)
    {
        if (line.Length == 0)
            return false;
        var c = line[0];
        return char.IsDigit(c) || (c == '-' && line.Length > 1 && char.IsDigit(line[1]));
    }

    private static bool TryParse01(string raw, out double v)
    {
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            return false;
        if (v < 0) v = 0;
        if (v > 1) v = 1;
        return true;
    }

    private static string Format(double v)
        => Math.Clamp(v, 0, 1).ToString("0.######", CultureInfo.InvariantCulture);
}
