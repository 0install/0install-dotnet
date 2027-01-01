---
uid: ZeroInstall.DesktopIntegration.Windows
summary: Windows-specific desktop integration code.
---
## Shared registry keys

An app can be registered as one possible handler for a file type and also be the default for it. Both use the same registry key, but can be removed independently. Zero Install therefore records in the key what it is needed for and only deletes it once nothing needs it anymore.

## Default apps

Windows protects the user's choice of default apps against changes by other programs. Zero Install tries to set it anyway. If Windows denies this, a <xref:ZeroInstall.DesktopIntegration.Windows.DefaultAppException> is thrown. <xref:ZeroInstall.DesktopIntegration.IntegrationManager> handles this by first applying all remaining access points and then opening the Windows Settings, so that the user can make the choice there. This is only possible if the feed contains an <xref:ZeroInstall.Model.Capabilities.AppRegistration> for the app. Without one, or in batch mode, the problem is only logged.

Machine-wide defaults are not protected like this and are set directly.

The previous default is not recorded. So it is not restored when an app stops being the default.

## Stubs

Some places in Windows expect the path of an EXE that represents a specific app, for example to display its name and icon. <xref:ZeroInstall.DesktopIntegration.Windows.StubBuilder> generates small EXEs for this purpose:

```mermaid
flowchart LR
    windows["Windows Explorer,<br>command-line, etc."] --> stub["Stub EXE<br>with name and icon of app"]
    registry[("Registry")] -.->|current location<br>of Zero Install| stub
    stub --> zeroInstall["0install run FEED"]
    zeroInstall --> app[App]
```

Stubs look up the location of Zero Install each time they run, so they keep working if it is moved.

A stub for a command is only generated once and then reused. Changes to the name or icon in the feed do not affect existing stubs. Stubs for aliases are an exception and are generated again each time the alias is applied.

## API
