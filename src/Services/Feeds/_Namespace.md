---
uid: ZeroInstall.Services.Feeds
summary: Picking, downloading and verifying feeds.
---
```mermaid
flowchart LR
    selections[ISelectionsManager] --> feeds[IFeedManager]
    feeds --> cache[("IFeedCache")]
    feeds --> trust[ITrustManager]
    catalogs[ICatalogManager] --> trust
    trust --> openPgp[IOpenPgp]
    trust --> trustDB[("TrustDB")]
```

<xref:ZeroInstall.Services.Feeds.IFeedManager> is the central access point for feeds. It downloads them, has them checked by <xref:ZeroInstall.Services.Feeds.ITrustManager> and then stores them in the <xref:ZeroInstall.Store.Feeds.IFeedCache>. Catalogs, which list feeds, are handled separately by <xref:ZeroInstall.Services.Feeds.ICatalogManager> but need to pass the same kind of signature check.

<xref:ZeroInstall.Services.Feeds.ISelectionsManager> is used after solving. Selections only contain what is needed to run an app. To download missing implementations, it looks up the original entries in the feeds they came from.

## Freshness

Getting a feed from <xref:ZeroInstall.Services.Feeds.IFeedManager> is optimized for speed. If there is a cached copy, it is returned even if it is outdated:

```mermaid
flowchart TD
    request["feedManager[feedUri]"] --> cached{"In cache and<br>Refresh not set?"}
    cached -->|no| download[Download and verify]
    cached -->|yes| old{"Older than<br>Config.Freshness?"}
    old -->|yes| stale[Set Stale to true]
    stale --> return
    old -->|no| return[Return feed]
    download --> return
```

It is up to the caller to check <xref:ZeroInstall.Services.Feeds.IFeedManager.ShouldRefresh> afterwards and decide what to do. For example, an app can be launched right away using the cached feeds and then be updated in the background.

For a single feed, <xref:ZeroInstall.Services.Feeds.FeedManagerExtensions.GetFresh*> does this for you. It downloads a stale feed again right away, but still returns the cached copy if this fails. To always download feeds, no matter how old the cached copies are, set <xref:ZeroInstall.Services.Feeds.IFeedManager.Refresh> instead.

For a few hours after trying to download a feed, it is never considered stale, even if the download failed. This avoids contacting an unavailable server again and again.

## Trust

Feeds from the web are verified before they are added to the cache. Feeds in the cache and local files are considered trusted and are not verified again.

<xref:ZeroInstall.Services.Feeds.ITrustManager> decides whether to accept the key that was used to sign a feed. <xref:ZeroInstall.Services.Feeds.IFeedManager> then compares the signature with the one of the cached feed:

```mermaid
flowchart TD
    start[Downloaded feed] --> trusted["Signed by key that is trusted for this domain?"]
    trusted -->|no| vouched["Feed not cached yet and key approved by key info server?"]
    trusted -->|yes| replay
    vouched -->|yes| trust([Trust key for this domain])
    vouched -->|no| ask[User trusts key?]
    ask -->|yes| trust
    ask -->|no| reject([Reject])
    trust --> replay["Signature older than that of cached feed?"]
    replay -->|no| cache([Add to cache])
    replay -->|yes| reject
```

Missing keys are downloaded from the same directory as the feed. This does not make them trusted, it only allows the signature to be checked.

Automatic approval based on the key info server can be turned off in the configuration and is limited to new feeds. If a feed that is already in use is suddenly signed with a different key, the user has to confirm this.

Rejecting older signatures prevents an attacker from hiding updates by serving an old version of a feed, which would still have a valid signature.

## Mirror

If a server is unavailable, feeds and keys are downloaded from a mirror instead. The mirror does not need to be trusted, because feeds from there have to pass the same checks. However, a mirror may lag behind the original server. An older feed from a mirror is therefore ignored in favor of the cached one, rather than being treated as an attack.

## API
