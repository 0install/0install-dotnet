---
uid: publishing
---

# Publishing

The <xref:ZeroInstall.Publish> namespace provides utilities for creating and modifying feed files. This provides the basis for the [Zero Install Publishing Tools](https://github.com/0install/0publish-win). You can also use it to create your own tools.

```mermaid
flowchart TD
    template[FeedTemplate] -->|new| feed
    builder[FeedBuilder] -->|detect from files| feed
    file[("Feed file")] -->|load| feed
    feed[Feed] <-->|modify| helpers["SetMissing(), AddVersion(),<br>FeedMerge, etc."]
    helpers -.->|each change| executor[ICommandExecutor]
    feed --> signed[SignedFeed]
    signed -->|save| output[("Feed file,<br>public key,<br>stylesheet")]
```

## Feed editing

Helper methods do not modify a feed directly. They pass each change to an <xref:NanoByte.Common.Undo.ICommandExecutor>. Use <xref:ZeroInstall.Publish.FeedEditing> for this to let the user undo changes, or <xref:NanoByte.Common.Undo.SimpleCommandExecutor> if you do not need this. Relative paths in the feed are resolved based on <xref:NanoByte.Common.Undo.ICommandExecutor.Path>.

Feeds must not be [normalized](xref:data-model#normalization) before editing them. The helper methods handle inheritance from groups themselves where needed.

## Set missing values

Values such as digests and download sizes can be left out when writing a feed by hand or generating it from a template. An empty digest, such as `sha256new=""`, also means "this needs to be calculated". The [.SetMissing()](xref:ZeroInstall.Publish.ImplementationExtensions#ZeroInstall_Publish_ImplementationExtensions_SetMissing_ZeroInstall_Model_Implementation_NanoByte_Common_Undo_ICommandExecutor_NanoByte_Common_Tasks_ITaskHandler_) extension method for <xref:ZeroInstall.Model.Implementation> determines these values by downloading and extracting the files.

To avoid unnecessary downloads, this only happens if the digest or the size of a download is missing. Other values, such as the MIME type of an archive, are filled in along the way but do not trigger a download by themselves. The same applies to sizes of downloads inside a recipe.

If a digest is already set, it is checked against the downloaded files. So if nothing is downloaded, an incorrect digest is not noticed.

## Feed signing

<xref:ZeroInstall.Publish.SignedFeed> combines a <xref:ZeroInstall.Model.Feed> with the key used to add an [OpenPGP signature](https://docs.0install.net/specifications/feed/#digital-signatures) when saving. Everything a user needs to open and verify the signed feed is placed next to it. An existing stylesheet is kept, so it can be customized.
