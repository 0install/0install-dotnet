// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Archives;

/// <summary>
/// Feature switches that allow trimmed apps to remove functionality they do not need.
/// </summary>
internal static class ArchiveFeatures
{
    private const string ExtendedFormatsName = "ZeroInstall.Archives.ExtendedFormats.IsSupported";

    /// <summary>
    /// Indicates whether archive formats beyond .zip, .tar, .tar.gz, .tar.bz2 and .tar.zst are available.
    /// </summary>
#if NET
    [FeatureSwitchDefinition(ExtendedFormatsName)]
#endif
    public static bool ExtendedFormats { get; } = !AppContext.TryGetSwitch(ExtendedFormatsName, out bool isEnabled) || isEnabled;
}
