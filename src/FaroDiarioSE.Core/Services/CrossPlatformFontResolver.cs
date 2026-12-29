using PdfSharp.Fonts;

namespace FaroDiarioSE.Core.Services;

public sealed class CrossPlatformFontResolver : IFontResolver
{
    private static readonly object SyncLock = new();
    private static bool _initialized;
    private static byte[]? _cachedFontBytes;

    public const string DefaultFontFamily = "FaroOcrSans";

    public static void EnsureInitialized()
    {
        if (_initialized)
            return;

        lock (SyncLock)
        {
            if (_initialized)
                return;

            GlobalFontSettings.FontResolver = new CrossPlatformFontResolver();
            _initialized = true;
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
    {
        return new FontResolverInfo(DefaultFontFamily);
    }

    public byte[]? GetFont(string faceName)
    {
        if (_cachedFontBytes is not null)
            return _cachedFontBytes;

        lock (SyncLock)
        {
            if (_cachedFontBytes is not null)
                return _cachedFontBytes;

            foreach (var path in GetPreferredFontPaths())
            {
                if (File.Exists(path))
                {
                    _cachedFontBytes = File.ReadAllBytes(path);
                    return _cachedFontBytes;
                }
            }

            foreach (var dir in GetFontSearchDirectories())
            {
                if (!Directory.Exists(dir))
                    continue;

                try
                {
                    var anyTtf = Directory.EnumerateFiles(dir, "*.ttf", SearchOption.AllDirectories)
                        .FirstOrDefault();
                    if (anyTtf is not null)
                    {
                        _cachedFontBytes = File.ReadAllBytes(anyTtf);
                        return _cachedFontBytes;
                    }
                }
                catch
                {
                    // Skip unreadable font subdirectories
                }
            }

            throw new FileNotFoundException(
                "Nenhuma fonte TrueType (.ttf) foi encontrada no sistema para gerar a camada de texto pesquisável.");
        }
    }

    private static IEnumerable<string> GetPreferredFontPaths()
    {
        if (OperatingSystem.IsWindows())
        {
            var winFonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            yield return Path.Combine(winFonts, "arial.ttf");
            yield return Path.Combine(winFonts, "calibri.ttf");
            yield return Path.Combine(winFonts, "segoeui.ttf");
            yield return Path.Combine(winFonts, "tahoma.ttf");
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return "/System/Library/Fonts/Supplemental/Arial.ttf";
            yield return "/System/Library/Fonts/Supplemental/Verdana.ttf";
            yield return "/Library/Fonts/Arial.ttf";
            yield return "/System/Library/Fonts/SFNS.ttf";
        }
        else
        {
            yield return "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf";
            yield return "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf";
            yield return "/usr/share/fonts/truetype/liberation2/LiberationSans-Regular.ttf";
            yield return "/usr/share/fonts/truetype/freefont/FreeSans.ttf";
            yield return "/usr/share/fonts/TTF/DejaVuSans.ttf";
            yield return "/usr/share/fonts/dejavu/DejaVuSans.ttf";
        }
    }

    private static IEnumerable<string> GetFontSearchDirectories()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return "/System/Library/Fonts/Supplemental";
            yield return "/Library/Fonts";
            yield return "/System/Library/Fonts";
        }
        else
        {
            yield return "/usr/share/fonts";
            yield return "/usr/local/share/fonts";
        }
    }
}
