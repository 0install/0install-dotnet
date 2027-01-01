---
uid: ZeroInstall.Store.Trust
summary: Structures and logic for [OpenPGP signatures](https://docs.0install.net/specifications/feed/#digital-signatures) and trust (which domains the user associates with which signatures).
---
This namespace answers the question "which key signed this?". Whether the user trusts that key for a specific domain is a separate question, answered by <xref:ZeroInstall.Services.Feeds.ITrustManager> with the help of the <xref:ZeroInstall.Model.Trust.TrustDB>. A <xref:ZeroInstall.Store.Trust.ValidSignature> on its own therefore does not mean that a feed is safe to use.

## Key rings

Verifying and creating signatures use the same implementation, but different key rings:

```mermaid
flowchart LR
    subgraph Consuming feeds
        verifying["OpenPgp.Verifying()"] --> cache[("0install cache directory<br>pubring.gpg")]
    end
    subgraph Publishing feeds
        signing["OpenPgp.Signing()"] --> home[("GnuPG home directory<br>secring.gpg")]
    end
```

Keys for verifying are downloaded automatically along with feeds. They are just a cache and can be downloaded again at any time. Keys for signing on the other hand belong to the user, who is responsible for creating them and keeping them safe.

Both key rings are accessed using Bouncy Castle rather than GnuPG, and only in the legacy `.gpg` format. GnuPG 2.1 and newer store secret keys in a different format. To use such a key for signing, including one newly created with <xref:ZeroInstall.Store.Trust.GnuPG.GenerateKey>, first export it to `secring.gpg` in the GnuPG home directory:

    gpg --output secring.gpg --export-secret-keys

<xref:ZeroInstall.Store.Trust.GnuPG> is an alternative implementation that runs the `gpg` command-line tool and can therefore use all keys known to it. It is not used by default.

## API
