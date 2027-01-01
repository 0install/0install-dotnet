---
uid: ZeroInstall.Publish.Merging
summary: Merges implementations from one feed into another.
---
The typical use-case is adding a new release, described by a feed of its own, to the main feed of an app.

The implementations could simply be appended along with everything they inherit from their groups. But then the feed would contain another copy of the same dependencies and commands for each release. Instead, each implementation is added to the existing group that it has the most in common with. If this group does not provide everything the implementation needs, the missing parts are placed in a new group inside of it.

Dependencies and bindings inherited from a group cannot be removed again. So a group is only suitable if the implementation needs all of them. Attributes and commands on the other hand can be overridden. Here it is enough for the implementation to have its own value, even if it differs from the group's. If no group is suitable, the root of the feed is used.

The implementation effectively has the same properties as before. Only the way they are distributed between the implementation and its groups changes.

Other parts of the feed, such as its name and description, are not merged.

## API
