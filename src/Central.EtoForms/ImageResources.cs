// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Streams;
using EtoIcon = Eto.Drawing.Icon;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Images embedded in this library.
/// </summary>
/// <remarks>Only access this on the GUI thread.</remarks>
internal static class ImageResources
{
    private static readonly Dictionary<string, Bitmap> _cache = [];

    private static Bitmap Get(string name)
    {
        if (!_cache.TryGetValue(name, out var bitmap))
        {
            using var stream = typeof(ImageResources).GetEmbeddedStream($"Images.{name}.png");
            _cache[name] = bitmap = new(stream);
        }
        return bitmap;
    }

    /// <summary>Placeholder icon for apps that have no icon of their own.</summary>
    public static Bitmap AppIcon => Get(nameof(AppIcon));

    /// <summary>Arrow pointing down, used by the intro.</summary>
    public static Bitmap ArrowDown => Get(nameof(ArrowDown));

    /// <summary>Arrow pointing right, used by the intro.</summary>
    public static Bitmap ArrowRight => Get(nameof(ArrowRight));

    private static EtoIcon? _icon;

    /// <summary>The Zero Install icon.</summary>
    public static EtoIcon Icon => _icon ??= new(typeof(ImageResources).GetEmbeddedStream("icon.ico"));
}
