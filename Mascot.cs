using System.Reflection;

namespace KiwiHub;

/// <summary>Icone de l'application embarquee dans l'executable.</summary>
public static class Mascot
{
    private static readonly Assembly Asm = typeof(Mascot).Assembly;

    public static Icon? AppIcon
    {
        get
        {
            try
            {
                using var stream = Asm.GetManifestResourceStream("app.ico");
                return stream == null ? null : new Icon(stream);
            }
            catch { return null; }
        }
    }
}
