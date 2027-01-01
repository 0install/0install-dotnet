---
uid: ZeroInstall.DesktopIntegration.AccessPoints
summary: Structures for parsing and in-memory representation of access points applied to a system.
---
There are three kinds of access points. They differ in where they get their details from:

```mermaid
flowchart LR
    command["CommandAccessPoint<br>(menu entry, alias, etc.)"] -->|launches| model[Command in feed]
    default["DefaultAccessPoint<br>(file type, URL protocol, etc.)"] -->|refers to one| capability[Capability in app list]
    registration[CapabilityRegistration] -->|covers all| capability
```

<xref:ZeroInstall.DesktopIntegration.AccessPoints.CapabilityRegistration> makes an app known to the system as one of the possible choices, such as in an "Open with" menu. A <xref:ZeroInstall.DesktopIntegration.AccessPoints.DefaultAccessPoint> goes further and makes the app the default choice. Both may register the same capability, so unapplying one of them must not break the other.

Context menu entries are a special case. There is no default to choose, so they are only added by a <xref:ZeroInstall.DesktopIntegration.AccessPoints.ContextMenu> access point and not by a capability registration.

## Conflicts

Access points do not know about each other. Instead, each one reports a list of conflict IDs describing what it lays claim to, such as `extension:.txt`. Two access points cannot be applied at the same time if they share a conflict ID. This works across different types of access points and different apps.

Access points and capabilities use separate conflict IDs. So multiple apps can register the same file type, but only one of them can be the default for it.

## API
