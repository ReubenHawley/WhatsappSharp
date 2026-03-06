# WhatsappSharp

Local-first C# MCP server scaffold for controlled personal WhatsApp account automation through a linked-device session.

## Project Structure
- `src/WhatsappSharp.McpServer`: domain/application/infrastructure scaffold.
- `tests/WhatsappSharp.McpServer.UnitTests`: unit tests for orchestration rules.
- `tests/WhatsappSharp.McpServer.IntegrationTests`: integration tests for message send flow.
- `docs/`: functional, requirements, technical design docs.
- `docs/adr/`: architecture decision records.

## Build and Test
```bash
dotnet build WhatsappSharp.slnx
dotnet test WhatsappSharp.slnx
```
