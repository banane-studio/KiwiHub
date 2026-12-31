using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace KiwiHub;

/// <summary>
/// Illustration de jeu pour la grille de l'onglet Web : jaquette locale raisonnable si
/// presente a cote de l'executable, sinon icone de l'executable. Retourne une data URL
/// image compacte, ou une chaine vide (l'interface affiche alors un repli avec initiale).
/// </summary>
public static class GameArtwork
{
    private const int CoverMaxSide = 256;
    private const int IconSide = 64;
    private const long MaxSourceBytes = 10 * 1024 * 1024;

    private static readonly string[] CoverKeywords =
    {
        "cover", "capsule", "boxart", "box-art", "folder", "header", "poster", "artwork"
    };

    private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };

    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string GetDataUrl(GameConfig? g)
    {
        if (g == null || string.IsNullOrWhiteSpace(g.Exe)) return "";
        try
        {
            var exe = g.Exe.Trim();
            if (!File.Exists(exe)) return "";
            var dir = Path.GetDirectoryName(exe) ?? "";
            var stamp = File.GetLastWriteTimeUtc(exe).Ticks;
            var cacheKey = exe + "|" + stamp;
            if (Cache.TryGetValue(cacheKey, out var cached)) return cached;

            var result = "";
            try { result = TryCover(dir); } catch { result = ""; }
            if (result.Length == 0)
            {
                try { result = TryExeIcon(exe); } catch { result = ""; }
            }
            Cache[cacheKey] = result;
            return result;
        }
        catch
        {
            return "";
        }
    }

    private static string TryCover(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return "";
        string? best = null;
        int bestScore = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (!ImageExtensions.Contains(ext)) continue;
                var stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                int score = 0;
                for (int i = 0; i < CoverKeywords.Length; i++)
                {
                    if (stem.Contains(CoverKeywords[i], StringComparison.Ordinal))
                    {
                        score = CoverKeywords.Length - i;
                        break;
                    }
                }
                if (score <= bestScore) continue;
                try
                {
                    var info = new FileInfo(file);
                    if (info.Length <= 0 || info.Length > MaxSourceBytes) continue;
                }
                catch { continue; }
                best = file;
                bestScore = score;
            }
        }
        catch { }

        if (best == null) return "";
        using var img = Image.FromFile(best);
        if (img.Width < 16 || img.Height < 16) return "";
        var scale = Math.Min(1.0, (double)CoverMaxSide / Math.Max(img.Width, img.Height));
        var w = Math.Max(1, (int)Math.Round(img.Width * scale));
        var h = Math.Max(1, (int)Math.Round(img.Height * scale));
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(9, 11, 16));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(img, 0, 0, w, h);
        }
        return SaveJpegDataUrl(bmp, 82);
    }

    private static string TryExeIcon(string exe)
    {
        using var icon = Icon.ExtractAssociatedIcon(exe);
        if (icon == null) return "";
        using var src = icon.ToBitmap();
        using var bmp = new Bitmap(IconSide, IconSide, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var scale = Math.Min((double)IconSide / src.Width, (double)IconSide / src.Height);
            var w = Math.Max(1, (int)Math.Round(src.Width * scale));
            var h = Math.Max(1, (int)Math.Round(src.Height * scale));
            g.DrawImage(src, (IconSide - w) / 2, (IconSide - h) / 2, w, h);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
    }

    private static string SaveJpegDataUrl(Bitmap bmp, long quality)
    {
        using var ms = new MemoryStream();
        var encoder = ImageCodecInfo.GetImageEncoders().FirstOrDefault(e => e.FormatID == ImageFormat.Jpeg.Guid);
        if (encoder != null)
        {
            using var parameters = new EncoderParameters(1);
            parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
            bmp.Save(ms, encoder, parameters);
        }
        else
        {
            bmp.Save(ms, ImageFormat.Jpeg);
        }
        return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
    }
}
