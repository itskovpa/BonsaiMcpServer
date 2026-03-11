# Bonsai MCP Server

An MCP (Model Context Protocol) server that enables AI-assisted development for [Bonsai-rx](https://bonsai-rx.org/) — a visual reactive programming framework for .NET.

Connect this server to Claude Code (or any MCP-compatible client) and interact with Bonsai programmatically: run workflows, create custom C# nodes, monitor errors, and manage extensions — all through natural language.

## Features

- **Run & Stop Workflows** — Launch `.bonsai` files with or without the editor GUI
- **Error Monitoring** — Capture and inspect Bonsai's stderr/status bar errors in real time
- **Create Source Nodes** — Generate custom `Source<T>` C# classes from a description
- **Create Transform Nodes** — Generate custom `Transform<TIn, TOut>` C# classes
- **Read & Update Extensions** — View and modify existing `.cs` extension files
- **Reload Extensions** — Hot-reload C# extensions without manually restarting Bonsai
- **Read & Write Workflow Graphs** — Parse, inspect, and modify `.bonsai` workflow XML (nodes, edges, properties)
- **Generate Workflows** — Add/remove nodes and connections programmatically

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Bonsai-rx](https://bonsai-rx.org/) (tested with Bonsai 2.4)
- [Claude Code](https://claude.ai/claude-code) or any MCP client

## Quick Start

### 1. Build

```bash
cd BonsaiMcpServer
dotnet build
dotnet publish -c Release -o bin/publish
```

### 2. Configure for Claude Code

Add to your project's local MCP config via the CLI:

```bash
claude mcp add-json bonsai '{
  "command": "dotnet",
  "args": [
    "run", "--project", "/path/to/BonsaiMcpServer/BonsaiMcpServer.csproj",
    "--",
    "--bonsai-exe", "/path/to/Bonsai64.exe",
    "--workspace", "/path/to/bonsai/workspace"
  ]
}' -s local
```

Or use the published DLL directly:

```bash
claude mcp add-json bonsai '{
  "command": "dotnet",
  "args": ["/path/to/BonsaiMcpServer/bin/publish/BonsaiMcpServer.dll",
    "--bonsai-exe", "/path/to/Bonsai64.exe",
    "--workspace", "/path/to/bonsai/workspace"
  ]
}' -s local
```

### 3. Restart Claude Code

The MCP server starts automatically when Claude Code launches.

## Configuration

The server resolves Bonsai paths in this priority order:

1. **CLI arguments** (highest): `--bonsai-exe` and `--workspace`
2. **Environment variables**: `BONSAI_EXE`, `BONSAI_WORKSPACE`
3. **Config file**: `bonsai-mcp.json` in the working directory or sibling directories
4. **Auto-detect**: Searches common installation paths

Example `bonsai-mcp.json`:

```json
{
  "BonsaiExePath": "C:/path/to/Bonsai64.exe",
  "WorkspacePath": "C:/path/to/bonsai/workspace"
}
```

## MCP Tools (24)

### Process & Errors
| Tool | Description |
|------|-------------|
| `run_workflow` | Start a `.bonsai` workflow file |
| `stop_workflow` | Stop the running Bonsai process |
| `get_status` | Check Bonsai process state and config |
| `get_errors` | Get recent errors/logs from Bonsai stderr |
| `clear_errors` | Clear the error buffer |

### Extensions
| Tool | Description |
|------|-------------|
| `reload_extensions` | Reload C# extensions (restarts workflow) |
| `list_extensions` | List `.cs` files in the Extensions folder |
| `create_source_node` | Generate a `Source<T>` node |
| `create_transform_node` | Generate a `Transform<TIn, TOut>` node |
| `read_extension` | Read an extension `.cs` file |
| `update_extension` | Update an extension `.cs` file |
| `list_custom_nodes` | List custom node files |

### Workflow Graph (v2)
| Tool | Description |
|------|-------------|
| `read_workflow` | Parse `.bonsai` file to JSON (nodes, edges, properties) |
| `get_node` | Get detailed info on a specific node (supports nested paths) |
| `set_node_property` | Update a property value on any node |
| `add_node` | Insert a new node into the workflow |
| `remove_node` | Delete a node and auto-fix edge indices |
| `add_edge` | Connect two nodes |
| `remove_edge` | Disconnect two nodes |
| `list_workflows` | List all `.bonsai` files in workspace |
| `read_expression_code` | Read C# code from ExpressionTransform nodes |
| `set_expression_code` | Write C# code into ExpressionTransform nodes |
| `create_workflow` | Create a new empty `.bonsai` file with namespace declarations |
| `create_pipeline` | Create a linear pipeline (nodes + edges) in one call |

## Usage Examples

Once connected, you can ask Claude things like:

- *"Run my Camera.bonsai workflow"*
- *"Create a transform node that converts frames to grayscale, applies a threshold, and finds contours"*
- *"Check for errors in Bonsai"*
- *"Create a source node that emits timestamps every second"*
- *"List my custom extensions"*
- *"Show me the graph structure of RunFlypad2.0.bonsai"*
- *"Change the COM port on the Device node to COM5"*
- *"Add a Timer node and connect it to the Merge node"*
- *"What expression code is in node 3?"*

## Tech Stack

- .NET 8.0
- [ModelContextProtocol SDK](https://www.nuget.org/packages/ModelContextProtocol) v1.1.0
- Microsoft.Extensions.Hosting for DI and lifecycle
- Stdio transport (newline-delimited JSON)

## Project Structure

```
BonsaiMcpServer/
  Program.cs                 # Entry point, CLI arg parsing, MCP server setup
  Core/
    BonsaiConfig.cs          # Config resolution (CLI > env > file > auto-detect)
    BonsaiProcess.cs         # Bonsai.exe process lifecycle management
    ErrorCollector.cs        # Thread-safe ring buffer for errors/logs
  Tools/
    WorkflowRunnerTools.cs   # run_workflow, stop_workflow, get_status
    ErrorMonitorTools.cs     # get_errors, clear_errors
    ExtensionTools.cs        # reload_extensions, list_extensions
    ScriptingTools.cs        # create_source_node, create_transform_node, etc.
    WorkflowTools.cs         # read_workflow, add_node, add_edge, etc.
  Core/
    WorkflowParser.cs        # .bonsai XML parser and mutator (XDocument-based)
```

## License

MIT
