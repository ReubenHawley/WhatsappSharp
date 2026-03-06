# Functional Design

## Purpose
WhatsappSharp is a personal-use MCP server that gives an AI agent controlled access to one user's WhatsApp account through a linked-device session.

## Core Functional Flows

### 1) Pair and restore session
1. User starts the server.
2. Server requests QR pairing from the adapter.
3. User links device in WhatsApp.
4. Session material is encrypted and persisted locally.
5. On restart, server restores session and reconnects.

### 2) Read chats and messages
1. Agent calls MCP tools/resources to list chats.
2. Server returns chats visible to the linked session and canonical local store.
3. Agent requests messages for a chat.
4. Server merges synced/runtime events with locally persisted history.

### 3) Send message with guardrails
1. Agent requests outbound send.
2. Policy layer evaluates rules (allowed contacts, confirmation requirements, rate limits).
3. If approved, adapter transmits outbound message.
4. Audit event is written with decision and result.

### 4) Media retrieval
1. Agent requests attachment metadata/content.
2. Server verifies policy and file constraints.
3. Media subsystem downloads/caches content and returns secure handle/path.

### 5) Real-time updates
1. Adapter emits inbound message and status events.
2. Server normalizes events into canonical model.
3. MCP subscriptions/resources expose updates to the agent.

## v1 Feature Set
- Single personal account per server instance.
- QR pairing and session persistence.
- Chat/message retrieval from linked session + local store.
- Outbound text send.
- Attachment metadata and download.
- Group/participant visibility where available.
- Event streaming to MCP clients.
- Local audit log and outbound safety policy hooks.

## Out of Scope (v1)
- WhatsApp Business Platform integration.
- Multi-tenant SaaS architecture.
- Bulk/campaign/template messaging.
- Unsupported claims of complete phone contacts or complete global history.
