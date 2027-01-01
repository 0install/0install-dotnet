---
uid: ZeroInstall.Services.Executors
summary: Launches implementations and injects the selected dependencies.
---
## Running and materializing

There are two ways to turn <xref:ZeroInstall.Model.Selection.Selections> into something that runs:

```mermaid
flowchart LR
    selections[Selections] --> executor[Executor]
    executor --> environment[EnvironmentBuilder]
    environment --> process[Process]
    selections --> materializer[Materializer]
    materializer --> script[Launcher script builder]
    script --> directory["Directory with launcher script<br>and copies of implementations"]
```

<xref:ZeroInstall.Services.Executors.Executor> sets up environment variables and the command-line for a new process. <xref:ZeroInstall.Services.Executors.Materializer> generates a script that does the same later on, without needing Zero Install. The script builders are derived from <xref:ZeroInstall.Services.Executors.EnvironmentBuilder>. This ensures that bindings, dependencies and runners are interpreted in the same way, no matter how an app is launched.

Command-lines may refer to environment variables set by bindings. They are therefore only expanded at the very end, after all bindings have been applied.

## Executables for bindings

The `<executable-in-path>` and `<executable-in-var>` bindings make a command of a dependency available as an executable file. However, running this command may require a runner and arguments, and different apps may need different versions of it. A file cannot express this on its own.

Instead, Zero Install deploys a generic run-environment executable under the requested name. It uses its own file name to find out which environment variable contains the actual command-line:

```mermaid
sequenceDiagram
    participant Executor
    participant App
    participant RunEnv as "tool"<br>(run-environment executable)
    participant Tool as Actual tool
    Executor->>App: Start with "tool" in PATH and<br>command-line in environment variable
    App->>RunEnv: Run "tool"
    RunEnv->>RunEnv: Get command-line from<br>environment variable
    RunEnv->>Tool: Run command-line
```

Since the command-line is passed on through the environment, each running app gets the version that was selected for it, even though they all share the same file.

## API
