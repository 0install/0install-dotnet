// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;

namespace ZeroInstall.DesktopIntegration.AccessPoints;

/// <summary>
/// Makes an application a default program of some kind (e.g. default web-browser, default e-mail client, ...).
/// </summary>
/// <seealso cref="Model.Capabilities.DefaultProgram"/>
[XmlType("default-program", Namespace = AppList.XmlNamespace)]
[Equatable, Cloneable]
public partial class DefaultProgram : DefaultAccessPoint
{
    /// <inheritdoc/>
    public override IEnumerable<string> GetConflictIDs(AppEntry appEntry)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        #endregion

        var capability = appEntry.LookupCapability<Model.Capabilities.DefaultProgram>(Capability);
        return [$"clients:{capability.Service}"];
    }

    /// <inheritdoc/>
    public override void Apply(AppEntry appEntry, Feed feed, IIconStore iconStore, bool machineWide)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (iconStore == null) throw new ArgumentNullException(nameof(iconStore));
        #endregion

        var capability = appEntry.LookupCapability<Model.Capabilities.DefaultProgram>(Capability);
        var target = new FeedTarget(appEntry.InterfaceUri, feed);
        if (WindowsUtils.IsWindows && machineWide) Windows.DefaultProgram.Register(target, capability, iconStore, machineWide, accessPoint: true);
        else if (UnixUtils.IsMacOSX) MacOS.DefaultProgram.Register(appEntry, target, capability, iconStore, machineWide, accessPoint: true);
        else if (UnixUtils.IsUnix) Unix.DefaultProgram.Register(target, capability, iconStore, machineWide, accessPoint: true);
    }

    /// <inheritdoc/>
    public override void Unapply(AppEntry appEntry, bool machineWide)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        #endregion

        var capability = appEntry.LookupCapability<Model.Capabilities.DefaultProgram>(Capability);
        if (WindowsUtils.IsWindows && machineWide) Windows.DefaultProgram.Unregister(capability, machineWide, accessPoint: true);
        else if (UnixUtils.IsMacOSX) MacOS.DefaultProgram.Unregister(appEntry, capability, machineWide, accessPoint: true);
        else if (UnixUtils.IsUnix) Unix.DefaultProgram.Unregister(capability, machineWide, accessPoint: true);
    }

    #region Conversion
    /// <summary>
    /// Returns the access point in the form "DefaultProgram". Not safe for parsing!
    /// </summary>
    public override string ToString() => "DefaultProgram";
    #endregion
}
