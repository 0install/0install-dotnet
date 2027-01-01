---
uid: ZeroInstall.DesktopIntegration
summary: Integrating applications with desktop environments (creating menu entries, etc.).
---
> [!NOTE]
> NuGet package: [ZeroInstall.DesktopIntegration](https://www.nuget.org/packages/ZeroInstall.DesktopIntegration/)

[!include[](README.md)]

## How it fits together

```mermaid
flowchart TD
    feed[Feed] -->|capabilities are copied| entry
    user([User]) -->|chooses| manager[IntegrationManager]
    manager -->|updates| list
    manager -->|Apply / Unapply| system["Desktop environment<br>(Windows, Unix or MacOS namespace)"]
    subgraph list[AppList]
        entry[AppEntry]
        entry --> capabilities[Capability list]
        entry --> points[Access points]
        points -.->|refer to by ID| capabilities
    end
```

Before changing anything, an integration manager checks for conflicts with access points that are already in the app list. If applying one of multiple access points fails, those that were newly applied are rolled back.

An <xref:ZeroInstall.DesktopIntegration.AppEntry> can be limited to specific computers using <xref:ZeroInstall.DesktopIntegration.AppEntry.Hostname>. On all other computers it is kept in the list, but is neither applied nor considered for conflicts.

## Platform-specific code

Types representing the same thing have the same name in each namespace. For example, this is how the different `FileType` classes relate to each other:

```mermaid
flowchart LR
    default["AccessPoints.FileType"] -->|refers to| capability["Capabilities.FileType"]
    registration["AccessPoints.CapabilityRegistration"] -->|covers| capability
    default -->|registers as default| platform["Windows.FileType,<br>Unix.FileType or<br>MacOS.FileType"]
    registration -->|registers as candidate| platform
    platform -->|modifies| system["Registry,<br>config files, etc."]
```

- <xref:ZeroInstall.Model.Capabilities> describes what the publisher specified in the feed.
- <xref:ZeroInstall.DesktopIntegration.AccessPoints> describes what the user chose. These classes are the same on all platforms and only pick the right implementation for the current one.
- <xref:ZeroInstall.DesktopIntegration.Windows>, <xref:ZeroInstall.DesktopIntegration.Unix> and <xref:ZeroInstall.DesktopIntegration.MacOS> contain the code that actually modifies the system. They never change the app list.

Access points that simply launch a command, such as menu entries and desktop icons, work in similar ways on each platform. They therefore share a single class there: <xref:ZeroInstall.DesktopIntegration.Windows.Shortcut>, <xref:ZeroInstall.DesktopIntegration.Unix.FreeDesktop> or <xref:ZeroInstall.DesktopIntegration.MacOS.DesktopEntry>. Aliases are an exception and have their own classes.

## Synchronization

<xref:ZeroInstall.DesktopIntegration.SyncIntegrationManager> performs a three-way merge. In addition to the local and the remote app list, it uses a copy of the app list from the last sync. This allows it to tell an app that was added on one computer from an app that was removed on the other.

```mermaid
sequenceDiagram
    participant Client as SyncIntegrationManager
    participant Server as Sync server
    Client->>Server: Download app list
    Server-->>Client: Encrypted app list and ETag
    Client->>Client: Merge with local app list, using last sync as base
    Client->>Client: Unapply removed apps, apply added apps
    Client->>Server: Upload app list, if ETag is still the same
    alt Changed by another client in the meantime
        Server-->>Client: Precondition failed
        Client->>Server: Start again
    else
        Server-->>Client: Success
        Client->>Client: Remember app list as last sync
    end
```

The app list is encrypted on the client using <xref:ZeroInstall.Store.Configuration.Config.SyncCryptoKey>. The server never sees this key, so it cannot read or merge app lists itself.

## API
