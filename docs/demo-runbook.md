# WhatsappSharp Demo Runbook

This runbook covers the first-run pairing flow, restart/restore flow, status inspection, SQLite verification, and the minimum MCP tools for the current demo host.

## Prerequisites

- Windows host. The default session secret protection uses DPAPI.
- .NET 10 SDK preview installed.
- Repository restored and built from `C:\Users\reube\.codex\worktrees\e119\WhatsappSharp`.

## Build And Start

Build the solution:

```powershell
dotnet build WhatsappSharp.slnx
```

Start the MCP host:

```powershell
dotnet run --project src/WhatsappSharp.Host/WhatsappSharp.Host.csproj --no-build
```

Default runtime artifacts are created under:

- `src/WhatsappSharp.Host/bin/Debug/net10.0/data/device-session.json`
- `src/WhatsappSharp.Host/bin/Debug/net10.0/data/current-pairing-qr.json`
- `src/WhatsappSharp.Host/bin/Debug/net10.0/data/whatsappsharp.db`
- `src/WhatsappSharp.Host/bin/Debug/net10.0/data/media-cache/`

## Expected Lifecycle States

First run:

1. `Uninitialized`
2. `Starting`
3. `PairingRequired`
4. `QrCodeAvailable`
5. `SyncingInitialData`
6. `Ready`

Restart with a valid stored session:

1. `Uninitialized`
2. `Starting`
3. `RestoringSession`
4. `SyncingInitialData`
5. `Ready`

Failure and recovery cases:

- Invalid stored session: `ReauthRequired`
- Session invalidation from live events: `ReauthRequired`
- Live disconnect while ready: `RestoringSession`
- Live reconnect after disconnect: `Ready`

## First-Run Pairing Flow

1. Start the host.
2. Confirm the QR presentation file exists at `src/WhatsappSharp.Host/bin/Debug/net10.0/data/current-pairing-qr.json`.
3. Confirm the host lifecycle reports `QrCodeAvailable`.
4. Complete device linking through the adapter-integrated pairing flow.
5. Verify the QR presentation file is removed after pairing succeeds.
6. Wait for initial sync to finish and confirm the lifecycle reaches `Ready`.

Success checks:

- `device-session.json` exists.
- `whatsappsharp.db` exists.
- `initial.overall` sync checkpoint is `Completed`.

## Restart And Restore Flow

1. Stop the host after a successful first run.
2. Start the host again with the same data directory.
3. Confirm the lifecycle moves through `RestoringSession` and `SyncingInitialData`.
4. Confirm the session metadata is marked `Restored`.
5. Confirm the lifecycle returns to `Ready`.

Success checks:

- No QR file is required on restart.
- Session status output shows `Restored`.
- The sync status remains `Completed`.

## Human-Readable Status Command

Run the offline status summary without starting the MCP stdio server:

```powershell
dotnet run --project src/WhatsappSharp.Host/WhatsappSharp.Host.csproj --no-build -- --status
```

Expected output includes:

- Current lifecycle state
- Last lifecycle transition and reason
- Session status
- Pairing QR availability
- Sync state and imported counts for chats, contacts, participants, and messages

## Verify Data In SQLite

The canonical database is `src/WhatsappSharp.Host/bin/Debug/net10.0/data/whatsappsharp.db`.

Verify these tables exist:

- `device_sessions`
- `chats`
- `contacts`
- `group_chats`
- `group_participants`
- `messages`
- `media_items`
- `sync_checkpoints`
- `audit_entries`
- `lifecycle_events`
- `processed_events`

Useful checks:

- `sync_checkpoints` contains `initial.chats`, `initial.messages`, and `initial.overall`
- `lifecycle_events` shows the current startup path
- `messages` and `chats` contain the imported records from initial sync
- `media_items` contains metadata rows without downloading bytes until requested

## Verify The Minimum MCP Tools

The current minimum tool surface is:

- `whatsapp.status.get`
- `whatsapp.auth.get_pairing_qr`
- `whatsapp.sync.get_status`
- `whatsapp.chats.list`
- `whatsapp.messages.list`
- `whatsapp.messages.send_text`

Verification expectations:

- `whatsapp.status.get` returns lifecycle state, connection state, QR availability, and sync summary.
- `whatsapp.auth.get_pairing_qr` only works while the lifecycle is `PairingRequired` or `QrCodeAvailable`.
- `whatsapp.chats.list` and `whatsapp.messages.list` read from the SQLite-backed canonical store.
- `whatsapp.messages.send_text` uses lifecycle readiness checks, allow/block/confirmation policy rules, audit logging, and the messaging adapter path.

## Operational Notes

- Logs are written to stderr so MCP stdout stays protocol-clean.
- Media content is downloaded only on demand and then cached under `media-cache`.
- If startup reports `ReauthRequired`, inspect the session file and pair again.
