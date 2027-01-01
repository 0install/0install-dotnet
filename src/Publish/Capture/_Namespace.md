---
uid: ZeroInstall.Publish.Capture
summary: Builds feeds by creating and comparing snapshots of the system before and after an application was installed.
---
This makes it possible to create a feed for an existing Windows app that is only available as an installer. It is used by [0capture](https://docs.0install.net/tools/0capture/).

```mermaid
sequenceDiagram
    actor Publisher
    participant Session as CaptureSession
    participant Builder as FeedBuilder
    Publisher->>Session: Start()
    Session->>Session: Take snapshot
    Publisher->>Publisher: Install app
    Publisher->>Session: Diff()
    Session->>Session: Take another snapshot and compare
    Session->>Builder: Installation directory
    Builder-->>Publisher: Possible entry points
    Publisher->>Builder: Choose main entry point
    Publisher->>Session: Finish()
    Session->>Builder: Commands and capabilities
    Publisher->>Session: CollectFiles()
    Session->>Builder: Archive and digest
    Publisher->>Builder: Build()
    Builder-->>Publisher: Feed
```

A snapshot mainly lists which registry keys and directories exist in places relevant for desktop integration. The details are only read from the live system by `Finish()`. This means that the app must still be installed until the capture is finished.

Installers register absolute command-lines, while feeds refer to commands by name. <xref:ZeroInstall.Publish.Capture.CommandMapper> bridges this gap by finding the detected entry point that matches a command-line. Anything that does not point to one of these entry points is left out of the feed.

The installation directory can only be detected automatically if it is a new directory directly inside one of the "Program Files" directories. Otherwise, set <xref:ZeroInstall.Publish.Capture.CaptureSession.InstallationDir> before calling `Diff()`.

## API
