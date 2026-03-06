# Technical Design

## Architecture Overview
The scaffold adopts a clean-boundary layout:

- `Domain`: canonical records/events and audit types.
- `Application`: orchestration and policy-aware use cases.
- `Infrastructure`: adapter and storage implementations.
- `tests/*`: unit and integration coverage.

## Core Components

### MCP Host Interface (planned)
Will expose tools/resources/prompts/subscriptions mapped to application use cases.

### WhatsApp Session Adapter
Encapsulates QR pairing, connection lifecycle, send/receive operations, and event translation.

### Canonical Local Store (planned)
Will persist chats, messages, contacts, groups, media, sync cursors, and audit entries.

### Policy and Safety Layer
Evaluates outbound permissions before send operations.

### Audit Log
Captures allow/deny outcomes and send results for local transparency.

## Current Scaffold (Implemented)
- `MessagingCoordinator` orchestrates outbound send flow.
- `IWhatsappSessionAdapter` isolates transport details.
- `ISafetyPolicyEvaluator` enforces outbound control rules.
- `IAuditLog` records decision/result events.
- In-memory adapter/policy/audit implementations for local testing.

## Data Contracts
- `SendMessageRequest`
- `SendMessageResult`
- `AuditEntry`
- `AuditAction`

## Error Handling Strategy
- Disconnected sessions are rejected before send and audited.
- Policy-denied sends are rejected and audited.
- Successful sends are audited after provider acknowledgment.

## Testing Strategy
- Unit tests validate orchestration decisions and guardrails.
- Integration tests validate adapter + policy + coordinator behavior together.
- Future work: MCP tool contract tests and persistent store integration tests.
