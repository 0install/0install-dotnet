// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;

namespace ZeroInstall.Model;

/// <summary>
/// An exclusion like <c>!2.0</c> as a part of a <see cref="VersionRange"/>. Intersecting multiple exclusions results in a single one with multiple <see cref="Versions"/>.
/// </summary>
[Equatable]
public sealed partial record VersionRangePartExclude : VersionRangePart
{
    /// <summary>
    /// The versions to be excluded. Sorted and without duplicates.
    /// </summary>
    [OrderedEquality]
    public IReadOnlyList<ImplementationVersion> Versions { get; }

    /// <summary>
    /// Creates a new exclusion.
    /// </summary>
    /// <param name="version">The version to be excluded.</param>
    public VersionRangePartExclude(ImplementationVersion version)
        : this([version])
    {}

    private VersionRangePartExclude(IEnumerable<ImplementationVersion> versions)
    {
        Versions = versions.Distinct().OrderBy(x => x).ToArray();
    }

    /// <inheritdoc/>
    public override IEnumerable<VersionRangePart> Intersect(VersionRange versions)
    {
        #region Sanity checks
        if (versions == null) throw new ArgumentNullException(nameof(versions));
        #endregion

        if (versions.Parts is [])
            yield return this;

        foreach (var part in versions.Parts)
        {
            switch (part)
            {
                case VersionRangePartRange range:
                    if (!Versions.Any(range.Match)) yield return range;
                    else throw new NotSupportedException($"Unable to intersect {this} with {range}.");
                    break;

                case VersionRangePartExact exact:
                    if (Match(exact.Version)) yield return exact;
                    break;

                case VersionRangePartExclude exclude:
                    yield return new VersionRangePartExclude([..Versions, ..exclude.Versions]);
                    break;
            }
        }
    }

    /// <inheritdoc/>
    public override bool Match(ImplementationVersion version) => !Versions.Contains(version ?? throw new ArgumentNullException(nameof(version)));

    /// <summary>
    /// Appended to a version to get a lower bound just above it. Only skips unusual versions such as <c>1.0--1</c>.
    /// </summary>
    private const string JustAboveSuffix = "-0-pre";

    /// <summary>
    /// Returns a single exclusion in the form <c>!1.0</c> or multiple ones as ranges in the form <c>..!1.0|1.0-0-pre..!2.0|2.0-0-pre..</c>. Safe for parsing!
    /// </summary>
    public override string ToString()
    {
        if (Versions is [var single]) return $"!{single}";

        var output = new StringBuilder("..");
        foreach (var version in Versions)
            output.Append($"!{version}|{version}{JustAboveSuffix}..");
        return output.ToString();
    }
}
