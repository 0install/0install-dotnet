---
uid: ZeroInstall.Store.Manifests
summary: '[Manifests](https://docs.0install.net/specifications/manifest/) list every file, directory and symlink in the tree to allow for digest/hash calculation.'
---
A manifest is the link between the content of a directory and the digest that identifies it:

```mermaid
flowchart LR
    directory[Directory content] --> builder[ManifestBuilder]
    builder --> manifest[Manifest]
    manifest -->|hash| digest[ManifestDigest]
    digest --> name["Directory name in<br>IImplementationStore"]
    format[ManifestFormat] -.->|determines hash algorithm<br>and digest notation| manifest
```

Since the manifest contains a digest for each file, hashing just the manifest is enough to cover the entire directory. The manifest is also stored alongside the implementation. This makes it possible to tell exactly which files are affected if an implementation gets damaged.

The same directory has a different digest in each <xref:ZeroInstall.Store.Manifests.ManifestFormat>. A <xref:ZeroInstall.Model.ManifestDigest> can hold several of them, all describing the same content. The best supported one is used for verification.

## Timestamps

File timestamps are part of the manifest. This is a problem for archive formats like ZIP, which traditionally store local times without a time zone and only with a precision of two seconds. The same archive may then lead to different timestamps depending on how and where it was extracted.

If a digest does not match, verification therefore tries again with all timestamps rounded to two seconds and shifted by the same offset, covering all possible time zone differences. The manifest that matches is the one that gets stored, so it may list different timestamps than the files on disk. File contents, names and executable bits must always match exactly.

## API
