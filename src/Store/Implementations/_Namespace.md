---
uid: ZeroInstall.Store.Implementations
summary: On-disk storage for implementations, i.e. [implementation caches](https://docs.0install.net/details/cache/).
---
An <xref:ZeroInstall.Store.Implementations.IImplementationSink> is a place to add implementations to. An <xref:ZeroInstall.Store.Implementations.IImplementationStore> can also locate, verify and remove them. This split exists because adding to a machine-wide cache may require going through the <xref:store-service>, while anyone can read from it directly.

## Combining multiple stores

There are usually several implementation directories on a system. <xref:ZeroInstall.Store.Implementations.ImplementationStores.Default*> combines them into a single <xref:ZeroInstall.Store.Implementations.CompositeImplementationStore>. New implementations are added in the opposite order to the one used for finding them, so that they are shared between users whenever possible:

```mermaid
flowchart LR
    user[("User directory")]
    system[("Machine-wide directory")]
    custom[("Custom directories")]
    service["Store Service<br>(Windows, add only)"]

    find([Find]) --> user -.->|not found| system -.->|not found| custom
    add([Add]) --> service -.->|not possible| custom
    custom -.->|not possible| system -.->|not possible| user
```

When adding fails with an IO or access problem, the next directory is tried. The callback that builds the implementation may therefore run more than once and has to start from scratch each time. A <xref:ZeroInstall.Store.Implementations.DigestMismatchException> on the other hand is reported immediately, because the same content would be wrong everywhere.

## Lifecycle of an implementation

```mermaid
stateDiagram-v2
    state "Temporary directory" as Temp
    state "Directory named after digest" as Stored
    [*] --> Temp : Add()
    Temp --> Stored : digest matches
    Temp --> [*] : digest mismatch
    Stored --> [*] : Remove()
```

An implementation is built in a temporary directory inside the store and only moved to its final name once its digest has been verified. So a directory named after a digest is always complete, and its mere existence is enough to consider an implementation cached.

Implementations must never be modified after this. Apart from invalidating the digest, a change could also affect other implementations, because <xref:ZeroInstall.Store.Implementations.IImplementationStore.Optimise*> replaces identical files in different implementations with hardlinks. Write protection guards against accidental changes.

## API
