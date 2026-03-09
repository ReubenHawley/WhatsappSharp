# WhatsappSharp

WhatsappSharp is a local-first .NET MCP server for controlled WhatsApp automation.

Its long-term ambition is to give an AI agent carefully bounded access to a single personal WhatsApp account through a linked-device session, while keeping data, policy, audit history, and operational control local to the operator's machine.

Today, the repository delivers the demo host, lifecycle orchestration, canonical SQLite store, MCP tool surface, safety policy layer, media download path, restart and recovery coverage, and operator documentation. The transport-facing WhatsApp boundary is still represented by adapter interfaces and in-memory implementations, so this repository is best understood as a serious demo scaffold and application core rather than a production-ready WhatsApp integration.

## Project Ambition

The project is aiming at a practical middle ground between "toy MCP server" and "full platform product":

- Local-first operation. State, sync data, audit entries, and downloaded media live on disk under the local host output.
- Strong boundaries. Transport concerns stay behind WhatsApp adapter interfaces so the application and domain layers do not depend on protocol-specific details.
- Controlled automation. Outbound sends are routed through explicit lifecycle checks, policy evaluation, rate limiting, confirmation rules, and audit logging.
- Recoverable operation. Pairing, session restore, invalid-session handling, sync, and realtime recovery paths are modeled as lifecycle transitions and tested.
- Operator visibility. The host exposes both MCP tools and a human-readable `--status` command so the operator can inspect state without reverse engineering logs.

## Current State

Implemented in this repository:

- Executable worker host in `src/WhatsappSharp.Host`
- MCP stdio server with a minimum viable tool surface
- Lifecycle states from startup through pairing, sync, ready, reauth, and faulted conditions
- Encrypted local session persistence
- SQLite canonical store for chats, contacts, groups, messages, media metadata, sync checkpoints, audit entries, lifecycle events, and processed realtime events
- Bounded initial sync into the canonical store
- Realtime event ingestion with idempotency and recovery behavior
- Outbound safety policy enforcement
- Lazy media download and local cache
- Restart and recovery integration tests
- Human-readable status output
- Demo runbook and operator instructions

Not implemented yet:

- A real WhatsApp transport implementation behind the adapter interfaces
- Production deployment story
- Multi-account or multi-tenant hosting
- Business messaging workflows
- Rich MCP resources, prompts, or subscriptions beyond the current minimum tool set

## Scope

### In Scope

- One personal account per host instance
- Linked-device style session persistence
- Chat and message reads from the local canonical model
- Outbound text sending through policy and audit controls
- Media metadata persistence during sync
- On-demand media download and local caching
- Local diagnostics, auditability, and restart behavior

### Out Of Scope

- WhatsApp Business Platform support
- Campaign, blast, or bulk messaging
- SaaS account management
- Cloud-first storage architecture
- Guarantees of complete historical or contact coverage beyond what the linked session exposes

## Features

### Lifecycle And Recovery

- Startup determines whether the host should pair, restore, sync, or require reauthentication.
- Lifecycle transitions are persisted to the canonical store and logged.
- Invalid stored sessions move the host to `ReauthRequired`.
- Live disconnects move the host into a recovery path and reconnects return it to `Ready`.

### Canonical Local Store

SQLite persists:

- Device session metadata
- Chats
- Contacts
- Group chats
- Group participants
- Messages
- Media items
- Sync checkpoints
- Audit entries
- Lifecycle events
- Processed realtime events

### MCP Tool Surface

The current minimum viable tools are:

- `whatsapp.status.get`
- `whatsapp.auth.get_pairing_qr`
- `whatsapp.sync.get_status`
- `whatsapp.chats.list`
- `whatsapp.messages.list`
- `whatsapp.messages.send_text`

### Outbound Safety Controls

- Lifecycle readiness check
- Allowlist support
- Blocklist support
- Confirmation-required chat support
- Outbound rate guard
- Audit logging for deny, allow, and send-success outcomes

### Media Handling

- Media metadata is stored during sync
- Media bytes are downloaded only on demand
- Downloaded files are cached locally
- Failed downloads are surfaced clearly and marked in storage

### Diagnostics

- Structured logs for startup, pairing, sync, and recovery paths
- Sync counters and durations in logs
- Human-readable offline status via `--status`

## Architecture

The solution is split into clear layers:

- `src/WhatsappSharp.Host`
  - Executable worker host
  - MCP stdio transport
  - Status command entrypoint
- `src/WhatsappSharp.McpServer/Domain`
  - Canonical records, lifecycle states, sync snapshots, and audit types
- `src/WhatsappSharp.McpServer/Application`
  - Coordinators, read services, lifecycle transition service, MCP tool service, policy abstractions
- `src/WhatsappSharp.McpServer/Infrastructure`
  - SQLite store, session persistence, in-memory adapters, policy implementations, media fetcher
- `tests/WhatsappSharp.McpServer.UnitTests`
  - Unit coverage for lifecycle, pairing, policy, media, and orchestration behavior
- `tests/WhatsappSharp.McpServer.IntegrationTests`
  - Integration coverage for persistence, MCP host behavior, lifecycle recovery, and end-to-end flows
- `docs/`
  - Functional design, technical design, runbook, and ADRs

## Getting Started

### Prerequisites

- Windows
  - The default session protection uses Windows DPAPI.
- .NET 10 SDK preview
- PowerShell or another shell that can run `dotnet`

### Build

```powershell
dotnet build WhatsappSharp.slnx
```

### Run Tests

```powershell
dotnet test WhatsappSharp.slnx
```

### Start The Host

```powershell
dotnet run --project src/WhatsappSharp.Host/WhatsappSharp.Host.csproj --no-build
```

This starts the worker host and the MCP stdio transport.

### Show Human-Readable Status

```powershell
dotnet run --project src/WhatsappSharp.Host/WhatsappSharp.Host.csproj --no-build -- --status
```

This prints a summary of:

- current lifecycle state
- last lifecycle transition and reason
- stored session status
- pairing QR availability
- sync state and imported counts

## How To Use The Project

### As A Demo Host

Use the executable host to exercise the local lifecycle, pairing flow, sync behavior, MCP tools, and diagnostics. This is the primary current use case.

### As A Reference Architecture

Use the project structure and application layer as the place to integrate a real WhatsApp transport later. The adapter interfaces already separate:

- auth and session flow
- outbound messaging
- initial sync
- realtime events

### As A Local MCP Server Prototype

Use the host as a local MCP endpoint that an external client can connect to over stdio. The current tools are enough to demonstrate status inspection, pairing-state access, read-model queries, and guarded outbound text sending.

## MCP Usage Notes

The host communicates over stdio using JSON-RPC style MCP messages. Logging goes to stderr so stdout remains protocol-clean.

High-level expectations:

- `initialize` succeeds and advertises the tool capability set
- `tools/list` returns the minimum tool surface
- `tools/call` routes into the application layer
- `whatsapp.chats.list` and `whatsapp.messages.list` read from the SQLite-backed canonical model, not directly from live adapters

## Pairing, Startup, And Restart Behavior

### First Run

Expected lifecycle:

1. `Uninitialized`
2. `Starting`
3. `PairingRequired`
4. `QrCodeAvailable`
5. `SyncingInitialData`
6. `Ready`

On first run, the host creates a pairing QR presentation file and waits for the pairing path to complete through the adapter boundary.

### Restart With Valid Session

Expected lifecycle:

1. `Uninitialized`
2. `Starting`
3. `RestoringSession`
4. `SyncingInitialData`
5. `Ready`

The stored session is loaded, marked `Restored`, and a fresh sync pass runs before the host returns to `Ready`.

### Invalid Session Or Session Invalidation

- Invalid stored session at startup: `ReauthRequired`
- Live invalidation event: `ReauthRequired`

## Configuration

Runtime configuration currently comes from `src/WhatsappSharp.Host/appsettings.json`.

### Session Storage

- Section: `SessionStorage`
- Key: `FilePath`
- Purpose: path to the encrypted persisted device session file
- Default: `data/device-session.json`

### Pairing Presentation

- Section: `PairingPresentation`
- Key: `FilePath`
- Purpose: local JSON file containing the current pairing QR payload
- Default: `data/current-pairing-qr.json`

### Canonical Store

- Section: `CanonicalStore`
- Key: `FilePath`
- Purpose: SQLite database path
- Default: `data/whatsappsharp.db`

### Initial Sync

- Section: `InitialSync`
- Key: `MessagesPerChatLimit`
- Purpose: bounded message window per chat during initial sync
- Default: `50`

### Outbound Policy

- Section: `OutboundPolicy`
- Keys:
  - `AllowlistChatIds`
  - `BlocklistChatIds`
  - `ConfirmationRequiredChatIds`
  - `MaxMessagesPerMinute`
- Purpose: control which chats can receive outbound messages and at what rate

### Media Cache

- Section: `MediaCache`
- Key: `CacheDirectoryPath`
- Purpose: directory for downloaded media bytes
- Default: `data/media-cache`

### Logging

- Section: `Logging`
- Purpose: normal .NET log level control
- Important note: host logs are intentionally written to stderr

### Overriding Configuration

The host supports normal .NET configuration overrides, including environment variables. Examples:

- `SessionStorage__FilePath`
- `PairingPresentation__FilePath`
- `CanonicalStore__FilePath`
- `InitialSync__MessagesPerChatLimit`
- `OutboundPolicy__MaxMessagesPerMinute`
- `MediaCache__CacheDirectoryPath`

## Runtime Artifacts

By default, running the host creates or updates these files under the built host output directory:

- `data/device-session.json`
- `data/current-pairing-qr.json`
- `data/whatsappsharp.db`
- `data/media-cache/`

The SQLite database is the canonical local model. The session file contains encrypted session material. The QR file is a local presentation artifact for the current pairing code. The media cache contains on-demand downloads.

## Safety Model

The project is explicitly trying to avoid "agent can send anything anywhere" behavior.

Outbound sends are supposed to be:

- denied when the host is not `Ready`
- denied when a chat is blocked
- denied when a chat is outside an allowlist, if an allowlist is configured
- blocked pending confirmation when a chat requires explicit confirmation
- denied when the rate guard rejects the send
- audited whether denied, allowed, or successfully sent

## Testing

The repository currently includes:

- unit tests for startup, pairing, session persistence, policy evaluation, media download, and messaging orchestration
- integration tests for SQLite persistence, MCP host behavior, lifecycle recovery, and end-to-end message flow

Run the full suite:

```powershell
dotnet test WhatsappSharp.slnx
```

## Documentation

Additional project documentation:

- `docs/functional-design.md`
- `docs/technical-design.md`
- `docs/demo-runbook.md`
- `docs/adr/`

## Recommended Next Steps

If you want to move the project from demo scaffold toward a real system, the next major step is implementing a real WhatsApp transport behind the existing adapter interfaces while preserving:

- the canonical SQLite model
- lifecycle transition recording
- outbound policy enforcement
- audit logging
- MCP tool contract stability
