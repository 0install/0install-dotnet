---
uid: ZeroInstall.Services.Solvers
summary: Solves requirements by selecting a specific combination of implementations from feeds.
---
Solving is split into two parts. An <xref:ZeroInstall.Services.Solvers.ISelectionCandidateProvider> determines which implementations could be used for a single interface and which of them are preferable. An <xref:ZeroInstall.Services.Solvers.ISolver> then finds a combination of them that works together:

```mermaid
flowchart LR
    requirements[Requirements] --> solver[ISolver]
    solver -->|requirements for<br>one interface| provider[ISelectionCandidateProvider]
    provider -->|sorted candidates| solver
    feeds[Feeds] --> provider
    packages[Native packages] --> provider
    solver --> selections[Selections]
```

Solvers are not aware of concepts like stability or languages. They simply try to use the first candidates in each list, giving priority to the app itself over its dependencies.

## Solvers

By default, two solvers are combined using a <xref:ZeroInstall.Services.Solvers.FallbackSolver>:

```mermaid
flowchart LR
    requirements[Requirements] --> backtracking[BacktrackingSolver]
    backtracking -->|solution found| selections[Selections]
    backtracking -->|no solution found| sat[SatSolver]
    sat -->|solution found| selections
    sat -->|no solution exists| exception["SolverException<br>with explanation"]
```

<xref:ZeroInstall.Services.Solvers.BacktrackingSolver> covers typical dependency graphs. It does not find all possible solutions and gives up if it has to backtrack too often. So its failure does not mean that there is no solution. <xref:ZeroInstall.Services.Solvers.SatSolver> considers all combinations and can also explain why none of them work.

## Order of candidates

<xref:ZeroInstall.Services.Solvers.SelectionCandidateComparer> applies a number of criteria one after another. The most important consequences are:

- Implementations explicitly preferred by the user always come first, followed by those in a language the user understands.
- Stability is more important than the version. A newer testing version is only used if there is no suitable stable one, unless the user has chosen to help with testing.
- Being cached is normally just a tie-breaker. But if the user has limited the <xref:ZeroInstall.Store.Configuration.Config.NetworkUse>, cached implementations are preferred over ones that would have to be downloaded, even if they are older or less stable. A metered connection alone does not have this effect.

## Unavailable feeds

A feed may refer to additional feeds, and not all of them are necessarily needed. If one cannot be loaded, this is recorded and solving continues without it. The problem is only reported to the user if no solution is found.

## API
