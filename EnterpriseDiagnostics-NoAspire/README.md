# Enterprise Diagnostics - Dapr Workflow (no Aspire)

A Dapr Workflow application that performs a comprehensive diagnostics scan for the starship USS Enterprise. The workflow uses the fan-out/fan-in pattern to run four parallel system analyses (hull, warp core, security protocols, and weapon systems), generates prioritized recommendations from the combined results, and sends a bridge notification with the final report. Each activity returns mocked diagnostic data.

## Architecture

### Technology Stack

- **Dapr Workflow** - Durable workflow execution with fan-out/fan-in pattern
- **Redis** - State store for workflow persistence (started by `dapr init`)

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download)
- [Docker](https://www.docker.com/products/docker-desktop/) or [Podman](https://podman.io/docs/installation)
- [Dapr CLI](https://docs.dapr.io/getting-started/install-dapr-cli/) 1.19 with Dapr runtime 1.19.2 (`dapr init --runtime-version 1.19.2`)

## Workflow Diagram

```mermaid
graph TD
    A[Start Diagnostics] --> B[Fan-Out: Parallel Analysis]
    B --> C1[Analyze Hull]
    B --> C2[Analyze Warp Core]
    B --> C3[Analyze Security Protocols]
    B --> C4[Analyze Weapon Systems]
    C1 --> D[Fan-In: Wait for All]
    C2 --> D
    C3 --> D
    C4 --> D
    D --> E[Generate Recommendations]
    E --> F[Notify Bridge]
    F --> G[Diagnostics Complete]

    style A fill:#2563eb,color:#fff
    style B fill:#7c3aed,color:#fff
    style C1 fill:#059669,color:#fff
    style C2 fill:#059669,color:#fff
    style C3 fill:#059669,color:#fff
    style C4 fill:#059669,color:#fff
    style D fill:#7c3aed,color:#fff
    style E fill:#d97706,color:#fff
    style F fill:#dc2626,color:#fff
    style G fill:#2563eb,color:#fff
```

## Running the Application

Start the application from this folder (needs `dapr init`, which provides Redis on port 6379 for the state store):

```shell
dapr run -f .
```

This runs the ApiService with a Dapr sidecar, as configured in `dapr.yaml`. It listens on port 5467.

## API Endpoints

| Method | Endpoint | Description |
|--------|----------|-------------|
| POST | `/start` | Start a new diagnostics workflow |
| GET | `/status/{instanceId}` | Get workflow status and output |
| POST | `/pause/{instanceId}` | Pause a running workflow |
| POST | `/resume/{instanceId}` | Resume a paused workflow |
| POST | `/terminate/{instanceId}` | Terminate a workflow |

### Examples

**Start a diagnostics workflow:**
```shell
curl -X POST http://localhost:5467/start \
  -H "Content-Type: application/json" \
  -d '{
    "id": "diag-001",
    "shipName": "USS Enterprise NCC-1701-D",
    "diagnosticsDate": "2370-04-08",
    "engineerName": "Geordi La Forge"
  }'
```

**Check workflow status:**
```shell
curl http://localhost:5467/status/diag-001
```

**Pause a workflow:**
```shell
curl -X POST http://localhost:5467/pause/diag-001
```

**Resume a workflow:**
```shell
curl -X POST http://localhost:5467/resume/diag-001
```

**Terminate a workflow:**
```shell
curl -X POST http://localhost:5467/terminate/diag-001
```

You can also use the HTTP file at [`EnterpriseDiagnostics.ApiService/EnterpriseDiagnostics.ApiService.http`](EnterpriseDiagnostics.ApiService/EnterpriseDiagnostics.ApiService.http) with the VS Code REST Client extension or JetBrains HTTP Client.

## Inspect the workflows with the Dapr Dev Dashboard

The [Dapr Dev Dashboard](https://github.com/diagridio/dev-dashboard) is a local dev tool that shows the Dapr apps running on your machine. This solution doesn't start it, so install it and start it yourself.

Install it on macOS or Linux:

```sh
curl -sSL https://raw.githubusercontent.com/diagridio/dev-dashboard/main/scripts/install.sh | sh
```

Or on Windows (PowerShell):

```powershell
iwr -useb https://raw.githubusercontent.com/diagridio/dev-dashboard/main/scripts/install.ps1 | iex
```

Start it while the demo is running:

```sh
diagrid-dev-dashboard
```

It opens your browser at `http://localhost:9090`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/workflow-overview-dark.png">
  <img alt="Dapr Dev Dashboard: workflow overview" src="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/workflow-overview-light.png">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/workflow-detail-dark.png">
  <img alt="Dapr Dev Dashboard: workflow detail" src="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/workflow-detail-light.png">
</picture>
