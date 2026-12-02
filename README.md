# Dapr Workflow Versioning

> *Your in-flight workflows called and they do not want breaking changes.*

This repository contains the demo code for a talk on **Dapr Workflow versioning**. It shows what goes wrong when you deploy a breaking workflow change while older workflow instances are still running ("in-flight"), and how to evolve a workflow safely using Dapr's two versioning techniques:

- **`IsPatched`** — for small, additive changes within an existing workflow.
- **Named versioning** — for large, breaking changes via a new workflow type (e.g. `DiagnosticsWorkflowV2`).

## The Problem

When V2 of a workflow is deployed, V1 instances may still be running. The workflow engine will try to resume them against state that was written by V1 — but the V2 code expects different state, and replays will fail.

```mermaid
graph LR
    A[App with Workflow V2]
    B[Workflow Engine]
    C[(State Store<br/>V1 state)]
    A <--> B
    B --> C
    C --> B
```

The fix is to keep V1's behavior reachable for in-flight instances while running V2 for new ones.

## The Demo Scenario

A diagnostics workflow for the starship **USS Enterprise**. It analyzes ship subsystems, generates recommendations, and notifies the bridge. The workflow is deliberately evolved across three versions to exercise both versioning techniques.

### V0 — Initial workflow (sequential)

```mermaid
flowchart LR
    Start([Start]) --> Hull[Analyze Hull]
    Hull --> Warp[Analyze Warp Core]
    Warp --> Sec[Analyze Security]
    Sec --> Rec[Generate Recommendations]
    Rec --> Notify[Notify Bridge]
    Notify --> End([End])
```

### V1 — Patched (`IsPatched`)

A weapon-systems analysis is added. Existing in-flight instances skip the new branch via `context.IsPatched("AddWeaponsAnalysis")`; new instances run the full path.

### V2 — Named version (fan-out / fan-in)

A new workflow type, `DiagnosticsWorkflowV2`, runs all four analyses in parallel. V1 stays registered so in-flight V1 instances keep completing.

```mermaid
flowchart TD
    Start([Start V2]) --> Fan{Fan-out}
    Fan --> Hull[Analyze Hull]
    Fan --> Warp[Analyze Warp Core]
    Fan --> Sec[Analyze Security]
    Fan --> Weap[Analyze Weapons]
    Hull --> Join{Fan-in}
    Warp --> Join
    Sec --> Join
    Weap --> Join
    Join --> Rec[Generate Recommendations]
    Rec --> Notify[Notify Bridge]
    Notify --> End([End])
```

### V3 — Adds retry policies

`DiagnosticsWorkflowV3` adds a `WorkflowRetryPolicy` (5 attempts, 3s initial, 1.5x backoff) to every activity call.

## Architecture

Two solutions ship side by side. The Aspire one is the demo starting point that evolves through the versions live; the no-Aspire one is the finished reference.

### `EnterpriseDiagnostics` — demo solution, local Dapr via .NET Aspire

```mermaid
graph LR
    Service[ApiService]
    Sidecar[Dapr Sidecar<br/>Workflow Engine]
    Store[(Valkey<br/>State Store)]
    Service <--> Sidecar
    Sidecar --> Store
    Store --> Sidecar
```

- .NET 10 + Aspire CLI orchestrates the ApiService, Dapr sidecar, Valkey state store, and the Dapr Dev Dashboard
- Conversation API (Anthropic) component is available; activities use mocked outputs by default
- Ships with V0 active and V2/V3 as `.cs.temp` files so the talk can introduce each version step by step

### `EnterpriseDiagnostics-NoAspire` — final reference solution, no Aspire

```mermaid
graph LR
    Service[ApiService]
    Sidecar[Dapr Sidecar<br/>Workflow Engine]
    Store[(Local State Store)]
    Service <--> Sidecar
    Sidecar --> Store
    Store --> Sidecar
```

- Same workflow code, but **no Aspire** — run with `dapr run -f .` using the included `dapr.yaml`
- Contains the **final state of all three workflow versions** (`DiagnosticsWorkflow`, `DiagnosticsWorkflowV2`, `DiagnosticsWorkflowV3`) registered side by side
- Use this solution as a reference for the completed implementation, not to follow the demo evolution

## Getting Started

Prerequisites:

- [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) (the `global.json` pins 10.0.400 or a later 10.0 patch)
- [Aspire CLI](https://aspire.dev/get-started/install-cli/) 13.6.5 (see below). The demo uses Aspire 13.x packages, so don't install the 17.x CLI.
- [Docker Desktop](https://www.docker.com/products/docker-desktop/)
- [Dapr CLI](https://docs.dapr.io/getting-started/install-dapr-cli/) 1.19 with Dapr runtime 1.19.2 (see below, for the local Dapr solution)
- [Diagrid CLI](https://docs.diagrid.io/) (for the Diagrid solution)

### Dapr runtime 1.19.2

If you have an older Dapr runtime initialized (for example 1.16 from an earlier demo), remove it first:

```shell
dapr uninstall
dapr init --runtime-version 1.19.2
dapr --version
```

`dapr --version` must show `Runtime version: 1.19.2`.

### Aspire CLI 13.6.5

Install exactly this version (macOS and Linux):

```shell
curl -fsSL https://aka.ms/aspire/get/install.sh | bash -s -- --version 13.6.5
```

On Windows (PowerShell):

```powershell
iex "& { $(irm https://aka.ms/aspire/get/install.ps1) } -Version 13.6.5"
```

Check it with `aspire --version`, which must show `13.6.5`. If you already have a newer Aspire CLI, run the command above again to replace it.

Run the local Dapr version:

```shell
cd EnterpriseDiagnostics
aspire run
```

Trigger workflows via the `.http` file in `EnterpriseDiagnostics.ApiService` or:

```shell
curl -X POST http://localhost:5467/start \
  -H "Content-Type: application/json" \
  -d '{"id":"diag-001","shipName":"USS Enterprise NCC-1701-D","diagnosticsDate":"2370-04-08","engineerName":"Geordi La Forge"}'
```

Each solution's own README has the full API surface and run details.

## Inspect the workflows with the Dapr Dev Dashboard

The [Dapr Dev Dashboard](https://github.com/diagridio/dev-dashboard) is a local dev tool that shows the Dapr apps running on your machine. It already runs as a container that the AppHost starts for you (the `diagrid-dashboard` resource), so you don't need to install anything. Open it from the Aspire dashboard's resource list by clicking the endpoint link of `diagrid-dashboard`, then browse the workflow instances, their status and execution history. This applies to the Aspire solution; the no-Aspire solution doesn't start it (see its README).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/workflow-overview-dark.png">
  <img alt="Dapr Dev Dashboard: workflow overview" src="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/workflow-overview-light.png">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/workflow-detail-dark.png">
  <img alt="Dapr Dev Dashboard: workflow detail" src="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/workflow-detail-light.png">
</picture>

## Tips

- Always version your workflows once you have a system running in production.
- Use `IsPatched` for small, additive changes.
- Use named versioning for large or breaking changes.

More: [Dapr workflow versioning docs](https://docs.dapr.io/developing-applications/building-blocks/workflow/workflow-versioning/)

## Resources

- [Dapr Dev Dashboard](https://github.com/diagridio/dev-dashboard)
- [Dapr University](https://www.diagrid.io/dapr-university)
- [Diagrid](https://www.diagrid.io/catalyst)
