# Safety Notes

Unity MCP Agent is a local development tool. Treat connected AI agents as trusted local automation.

## Defaults

- Mutating tools should default to `dryRun=true`.
- Scene saving should require `saveScene=true`.
- Shared material asset mutation requires explicit opt-in where supported.
- Unity requests require a token generated under `Library/UnityMcpAgent/token.txt`.

## Recommended Workflow

1. Use `mcp_diagnose` when connection state is unclear.
2. Inspect scene/assets first.
3. Run mutating tools with `dryRun=true`.
4. Review the returned plan.
5. Re-run with `dryRun=false`.
6. Save scenes only when the result is confirmed.

See [Tool Safety Matrix](TOOLS.md) for per-tool risk levels.

## Not A Security Boundary

The token prevents accidental local requests, but this is not a hardened remote security boundary. Do not expose the Unity MCP HTTP server to untrusted networks.
