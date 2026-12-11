// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Store.Configuration;

/// <summary>
/// Marks <see cref="Config.SelfUpdateUri"/> as having <see cref="Config.DefaultSelfUpdateUri"/> as its default value.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class SelfUpdateUriDefaultValueAttribute() : DefaultValueAttribute((object?)null)
{
    /// <inheritdoc/>
    public override object Value => new FeedUri(Config.DefaultSelfUpdateUri);
}
