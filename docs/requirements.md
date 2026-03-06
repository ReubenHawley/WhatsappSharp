# Requirements

## Functional Requirements

### FR-01 Single-account operation
The system shall support exactly one personal WhatsApp account per server instance in v1.

### FR-02 Linked-device onboarding
The system shall provide QR-based pairing for initial account linking and secure local restoration on restart.

### FR-03 Chat and message retrieval
The system shall expose chats and messages that are available through the linked session and/or persisted local canonical store.

### FR-04 Contact and group visibility
The system shall expose identities visible through linked-session chats, group participants, and contact cards exchanged in messages.

### FR-05 Outbound messaging
The system shall allow sending outbound text messages and supported media/documents subject to policy checks.

### FR-06 Media operations
The system shall expose attachment metadata and secure download for available media.

### FR-07 Event subscriptions
The system shall publish inbound message/status updates through MCP resources/subscriptions.

### FR-08 Local canonical store
The system shall persist chats, messages, contacts, groups, media metadata, sync cursors, and audit events locally.

### FR-09 Safety guardrails
The system shall enforce local confirmation/rule policies for sensitive outbound operations.

### FR-10 Auditing
The system shall record auditable entries for policy decisions and outbound action outcomes.

## Non-Functional Requirements

### NFR-01 Security first
Session secrets and persisted data shall be encrypted at rest with least-privilege defaults.

### NFR-02 Protocol isolation
WhatsApp transport/protocol integration shall be hidden behind an adapter boundary to contain upstream volatility.

### NFR-03 Maintainability
Domain and MCP layers shall remain decoupled from provider-specific protocol details.

### NFR-04 Graceful degradation
The system shall fail safely when disconnected, invalidated, rate-limited, or partially synchronized.

### NFR-05 Local-first operation
The default deployment mode shall be local execution with optional self-hosted remote mode later.

## Explicit Constraints
- No unsupported claim of complete historical retrieval.
- No unsupported claim of unrestricted phone address-book access.
- No stealth/hidden monitoring behaviors.
