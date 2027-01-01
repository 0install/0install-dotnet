# Store

Notes for changing the code in this directory.

## Keeping builders in sync

[DirectoryBuilder](FileSystem/DirectoryBuilder.cs) and [ManifestBuilder](Manifests/ManifestBuilder.cs) process the same operations. If they interpret one of them differently, the files on disk no longer match the digest. So any change to one of them may need a matching change to the other. See [FileSystem/_Namespace.md](FileSystem/_Namespace.md) for how they work together.

This also applies to files that are left out, such as AppleDouble files (`._name`). Both classes contain the rules for this. On macOS, `DirectoryBuilder` keeps these files on disk and only `ManifestBuilder` leaves them out.
