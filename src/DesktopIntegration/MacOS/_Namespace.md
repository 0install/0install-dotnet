---
uid: ZeroInstall.DesktopIntegration.MacOS
summary: macOS-specific desktop integration code.
---
## One bundle per app

macOS has no separate concept for menu entries, file type handlers, etc.. All of these are properties of an app bundle. Zero Install therefore generates a single bundle for each app, which is shared by multiple access points and capabilities. Each of them adds a "claim" to the bundle, describing what it needs:

```mermaid
flowchart LR
    menu[MenuEntry] -->|claim| bundle
    icon[DesktopIcon] -->|claim| bundle
    type[FileType] -->|claim| bundle
    protocol[UrlProtocol] -->|claim| bundle
    bundle["App bundle<br>in Applications folder"] --> zeroInstall["0install run FEED"]
```

The bundle is generated again from the remaining claims whenever one is added or removed. Once there are no claims left, the bundle is deleted. The claims are stored in the bundle's own `Info.plist`, so there is no separate state that could get out of sync.

A bundle can only launch one command when opened directly. If there are multiple menu entries or desktop icons for different commands of an app, the first one wins.

## Default handlers

When an app becomes the default for a file type or URL protocol, its claim also records the previous default. Removing the claim restores this, unless the user has picked another default in the meantime.

## Other integrations

Auto-start entries, context menu entries and browser native messaging hosts are not tied to a bundle on macOS. They are implemented as launch agents, Quick Actions and manifest files. Aliases work the same way as on other <xref:ZeroInstall.DesktopIntegration.Unix> systems.

## API
