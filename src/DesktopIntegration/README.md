# ZeroInstall.DesktopIntegration

Integrating applications with [desktop environments](https://docs.0install.net/details/desktop-integration/) (creating menu entries, etc.).

[Zero Install](https://0install.net/) is a decentralized cross-platform software installation system. This package is part of the [.NET implementation](https://github.com/0install/0install-dotnet) of Zero Install.

## Concepts

**Capabilities** describe what an app is able to do, such as opening a certain file type. They are specified by the publisher in the [feed](https://docs.0install.net/specifications/capabilities/) and have no effect on their own.

**Access points** describe what the user wants, such as a menu entry or making the app the default for a file type. Some of them refer to a capability for the details. Applying an access point modifies the system, unapplying it reverts this.

The **app list** records which apps the user has added and which access points were applied for them. It is the source of truth for everything that Zero Install has changed on the desktop.

The app list also stores a copy of each app's capabilities. Access points are unapplied based on this copy rather than the current feed, which may have changed or become unavailable since. Use `IntegrationManager.UpdateApp()` to switch to the capabilities of a newer version of the feed. It unapplies the affected access points, replaces the copy and then applies them again.

## Integration managers

All changes should be made using an integration manager, which keeps the app list and the system in sync. `IntegrationManager` works with individual access points. Two other classes derive from it:

- With `CategoryIntegrationManager`, callers only choose categories such as "menu entries". It determines suitable access points based on the feed.
- With `SyncIntegrationManager`, the changes come from other computers via a [sync server](https://docs.0install.net/details/sync/). They are applied to the system in the same way as local changes.

An integration manager holds a lock for as long as it exists. This prevents other processes from changing the app list at the same time. So create integration managers as late as possible and dispose them right after use. If the lock is not released within a short time, creating another one fails with an `UnauthorizedAccessException`. The lock does not protect against creating a second integration manager on the same thread. Avoid this, since they would overwrite each other's changes.

To just read the app list, use `AppList.LoadSafe()`. This does not need the lock.

## Platform support

Not every access point is available on every platform. For example, "Send to" menu entries and AutoPlay handlers only exist on Windows, and there are no machine-wide desktop icons on Linux and macOS. Such access points are still added to the app list but have no effect. This allows the same app list to be shared between computers with different operating systems.

Creating command-line aliases on Windows is only supported by the .NET Framework version of this library.
