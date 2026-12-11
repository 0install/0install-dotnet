// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Model;

/// <summary>
/// Feature switches that allow trimmed apps to remove functionality they do not need.
/// </summary>
internal static class ModelFeatures
{
    private const string TypeConvertersName = "ZeroInstall.Model.TypeConverters.IsSupported";

    /// <summary>
    /// Indicates whether the design-time type converters for model types (e.g., <see cref="Architecture"/> and <see cref="ManifestDigest"/>) are available.
    /// </summary>
#if NET
    [FeatureSwitchDefinition(TypeConvertersName)]
#endif
    public static bool TypeConverters { get; } = !AppContext.TryGetSwitch(TypeConvertersName, out bool isEnabled) || isEnabled;
}
