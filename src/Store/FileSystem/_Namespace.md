---
uid: ZeroInstall.Store.FileSystem
summary: Interfaces and methods for building and reading <xref:file-system> structures.
---
See <xref:file-system> for an introduction to builders and how they are used to assemble implementations.

## Keeping disk and manifest in sync

<xref:ZeroInstall.Store.FileSystem.DirectoryBuilder> passes every operation on to an inner builder, usually a <xref:ZeroInstall.Store.Manifests.ManifestBuilder>. This calculates the digest while files are being written, instead of reading them again afterwards:

```mermaid
flowchart LR
    source["Archive extractor,<br>ReadDirectory, etc."] -->|IBuilder| directory[DirectoryBuilder]
    directory -->|writes| disk[("Directory on disk")]
    directory -->|IBuilder| manifest[ManifestBuilder]
    manifest --> digest[Manifest digest]
```

This only works if both builders end up with the same view of the directory. `DirectoryBuilder` therefore rejects anything the file system might interpret differently than the manifest does, such as names that differ only in case on a case-insensitive file system.
## Preserving Unix metadata

Executable bits and symlinks are part of an implementation's digest, but Windows cannot always represent them natively. They are stored like this instead:

```mermaid
flowchart TD
    executable[Executable file] -->|Unix| mode[Executable bit]
    executable -->|Windows| xbit["NTFS alternate data stream 'xbit'<br>and file metadata used by WSL"]
    symlink[Symlink] -->|Unix| native[Symlink]
    symlink -->|Windows| decision{"Points inside the implementation<br>and user may create symlinks?"}
    decision -->|yes| ntfs[NTFS symlink]
    decision -->|no| cygwin[Cygwin-style symlink file]
```

This metadata is easily lost, for example when copying files to another drive. When <xref:ZeroInstall.Store.FileSystem.ReadDirectory> reads from a file system without Unix metadata, it therefore also uses the `.manifest` file in the directory, if there is one, to restore the original state.

## API
