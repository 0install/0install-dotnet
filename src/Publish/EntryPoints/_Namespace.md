---
uid: ZeroInstall.Publish.EntryPoints
summary: Automatic detection of application entry points.
---
Helps publishers set up the appropriate <xref:ZeroInstall.Model.Command>s and <xref:ZeroInstall.Model.Runner>s.

```mermaid
flowchart TD
    directory[Directory] --> detect[DetectCandidates]
    detect -->|for each executable file| candidate[Candidate]
    publisher([Publisher]) -->|corrects and adds details| candidate
    candidate -->|"CreateCommand()"| command[Command]
    command -.->|if needed| runner["Runner for<br>Java, Python, etc."]
```

A <xref:ZeroInstall.Publish.EntryPoints.Candidate> is only a guess. Some information cannot be reliably detected, such as the minimum version of Java a program needs. Candidates can therefore be modified before turning them into commands.

<xref:ZeroInstall.Publish.FeedBuilder> uses this to create a feed for a directory. All candidates become commands. The one chosen as the main candidate also provides the name, version and architecture for the feed.

## Overlapping types

A file may match multiple types. For example, an EXE may be a native Windows program, a .NET Framework program or a launcher for a modern .NET program. <xref:ZeroInstall.Publish.EntryPoints.DetectCandidates> tries the types in a fixed order and uses the first one that matches. So more specific types must come before more general ones.

Some programs consist of multiple files that could each be used as an entry point, such as the EXE and DLL of a modern .NET program. In this case only one of them is reported as a candidate.

## API
