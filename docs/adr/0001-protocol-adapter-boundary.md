# ADR 0001: Enforce a strict WhatsApp protocol adapter boundary

- Status: Accepted
- Date: 2026-03-06

## Context
The project targets personal WhatsApp linked-device access in C#, where ecosystem maturity can be weaker than Go precedents and upstream behavior can change unpredictably.

## Decision
All WhatsApp connectivity and protocol-specific behavior will be accessed only through `IWhatsappSessionAdapter`. Application/domain layers must not depend on provider-specific or protocol-specific details.

## Consequences

### Positive
- Limits blast radius when underlying transport changes.
- Keeps MCP/domain contracts stable.
- Improves testability through fake/in-memory adapters.

### Trade-offs
- Requires explicit mapping layers between provider data and canonical models.
- Adds abstraction code early in project life.

## Follow-up
Define additional adapter contracts for chat sync, media download, and event subscriptions as implementation progresses.
