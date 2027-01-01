---
uid: ZeroInstall.Store.Configuration
summary: User settings controlling network behavior, solving, etc..
---
## Layers

A <xref:ZeroInstall.Store.Configuration.Config> instance is the result of merging multiple sources, with later ones taking precedence:

```mermaid
flowchart LR
    defaults[Built-in defaults] --> machine[Machine-wide file]
    machine --> user[User file]
    user --> userPolicy["User group policy<br>(Windows)"]
    userPolicy --> machinePolicy["Machine group policy<br>(Windows)"]
    machinePolicy --> config[Config]
    config -.->|"Save()<br>only changed options"| user
```

Saving only writes options that were changed after loading or explicitly set using <xref:ZeroInstall.Store.Configuration.Config.SetOption*>. All others keep being inherited. Otherwise, saving would copy the current defaults and machine-wide settings into the user's file, and later changes to them would no longer have any effect for that user.

Options controlled by a [group policy](https://docs.0install.net/details/policy-settings/#windows-group-policy) are locked and cannot be changed using `SetOption()`.

## Network use

There are two properties for the level of network access, used for different purposes:

- <xref:ZeroInstall.Store.Configuration.Config.NetworkUse> is what the user configured. It decides whether files that are needed to continue may be downloaded at all.
- <xref:ZeroInstall.Store.Configuration.Config.EffectiveNetworkUse> also takes the current internet connection into account. It decides whether to perform optional downloads, such as refreshing feeds that are already cached.

So on a metered connection, missing files are still downloaded, but updates are postponed.

## API
