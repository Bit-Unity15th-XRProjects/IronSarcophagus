# UTerminal MCP Tools

You have access to a Unity Editor running the UTerminal MCP server.
This gives you both Unity Editor control AND a real terminal.

## Usage Patterns

- **Unity Editor operations** → Use `Unity.*` tools (ManageScene, ManageGameObject, ManageComponent, etc.)
- **Shell commands** → Use `UTerminal.Execute` (git, npm, dotnet, etc.)
- **Script creation** → Write file with Write tool, then `Unity.ManageScript` with action `compileCheck` to poll
- **C# one-off code** → Use `Unity.RunCode` (requires UTERMINAL_CODE_EXECUTE define + Roslyn DLLs)

## Workflow: Adding a Permanent Script

1. Write the .cs file using the Write tool
2. Call `Unity.ManageScript` with action `compileCheck` — poll until status is `ready`
3. Call `Unity.ManageComponent` to attach the script to a GameObject

## Available Tool Categories

### Unity Editor Tools
- `Unity.ManageScene` — Load, save, create, list scenes
- `Unity.ManageGameObject` — Create, delete, find, rename, move GameObjects
- `Unity.ManageComponent` — Add, remove, inspect, modify components
- `Unity.ManageScript` — Create, read, delete scripts + compile status check
- `Unity.AssetInfo` — Get detailed asset info or search project assets
- `Unity.ReadConsole` — Read Unity console log entries
- `Unity.EditorControl` — Execute menu items, play/pause/stop, refresh

### Terminal Tools (UTerminal Exclusive)
- `UTerminal.Execute` — Run shell commands (action: execute, command: "your command")
- `UTerminal.Execute` — Read terminal output (action: readOutput)
- `UTerminal.Execute` — Create new terminal tab (action: createSession)
- `UTerminal.Execute` — Send raw input (action: sendInput)
- `UTerminal.Execute` — List terminal sessions (action: listSessions)

## Common Pitfalls

- **Scripts need compilation** — After creating a .cs file, poll `Unity.ManageScript` compileCheck until `ready`
- **Scene changes need saving** — Call `Unity.ManageScene` save after modifications
- **Server disconnects during compile** — This is normal. Retry after a moment.
