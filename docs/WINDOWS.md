# Windows Notes

Unity MCP Agent is designed to work on Windows, macOS, and Linux editor environments. Windows can require one extra step because `HttpListener` may need URL ACL permission.

## Symptom

Unity MCP window shows that the server failed to start, or logs mention:

```text
Access is denied
```

## Fix

Open PowerShell as Administrator and run:

```powershell
netsh http add urlacl url=http://localhost:24892/ user=%USERNAME%
netsh http add urlacl url=http://127.0.0.1:24892/ user=%USERNAME%
```

Then restart the Unity MCP server.

If you changed the port in Unity, replace `24892` with the chosen port.

## Port In Use

If another process is using the port, change the port in the Unity MCP window and set the same value in your AI client environment:

```json
{
  "UNITY_MCP_PORT": "24900"
}
```
