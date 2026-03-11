# Bonsai MCP Server

MCP (Model Context Protocol) server for [Bonsai-rx](https://bonsai-rx.org/) - a visual reactive programming framework for .NET.

## Project Structure

```
BonsaiMcpServer/
  Program.cs                      # Entry point, configures MCP server with stdio transport
  Core/
    BonsaiConfig.cs               # Config: locates Bonsai.exe and workspace paths
    BonsaiProcess.cs              # Manages Bonsai.exe process lifecycle
    ErrorCollector.cs             # Thread-safe ring buffer for errors/logs
  Tools/
    WorkflowRunnerTools.cs        # MCP tools: run_workflow, stop_workflow, get_status
    ErrorMonitorTools.cs          # MCP tools: get_errors, clear_errors
    ExtensionTools.cs             # MCP tools: reload_extensions, list_extensions
    ScriptingTools.cs             # MCP tools: create_source_node, create_transform_node, etc.
    WorkflowTools.cs              # MCP tools: read/write .bonsai workflow graphs
  Core/
    WorkflowParser.cs             # XML parser/mutator for .bonsai workflow files
```

## Tech Stack

- .NET 8.0 console app
- `ModelContextProtocol` NuGet v1.1.0 (official C# MCP SDK)
- `Microsoft.Extensions.Hosting` for DI and lifecycle
- Stdio transport (newline-delimited JSON, NOT Content-Length framing)

## Build & Run

```bash
# Build
cd BonsaiMcpServer
dotnet build

# Publish (self-contained)
dotnet publish -c Release -o bin/publish

# Run directly
dotnet run --project BonsaiMcpServer
```

## Configuration

The server reads config in this priority order:
1. Environment variables: `BONSAI_EXE`, `BONSAI_WORKSPACE`
2. `bonsai-mcp.json` in the working directory
3. Auto-detect Bonsai installation

Example `bonsai-mcp.json`:
```json
{
  "BonsaiExePath": "C:/path/to/Bonsai64.exe",
  "WorkspacePath": "C:/path/to/bonsai/workspace"
}
```

## Claude Code Integration

The `.mcp.json` in the parent directory configures this server for Claude Code.
The server's working directory must be set to the Bonsai workspace folder
(where `bonsai-mcp.json` lives) so it can find the config.

## MCP Tools (24 total)

### Process & Error Tools
| Tool | Description |
|------|-------------|
| `run_workflow` | Start a .bonsai workflow file |
| `stop_workflow` | Stop the running Bonsai process |
| `get_status` | Check Bonsai process state |
| `get_errors` | Get recent errors/logs from Bonsai |
| `clear_errors` | Clear the error buffer |

### Extension Tools
| Tool | Description |
|------|-------------|
| `reload_extensions` | Reload C# extensions (restarts workflow) |
| `list_extensions` | List .cs files in Extensions folder |
| `create_source_node` | Generate a C# Source<T> node |
| `create_transform_node` | Generate a C# Transform<TIn,TOut> node |
| `read_extension` | Read an extension .cs file |
| `update_extension` | Update an extension .cs file |
| `list_custom_nodes` | List custom node files |

### Workflow Graph Tools (v2)
| Tool | Description |
|------|-------------|
| `read_workflow` | Parse .bonsai file → JSON with nodes, edges, properties |
| `get_node` | Get detailed info on a node (supports nested path "0.3.2") |
| `set_node_property` | Update a property value on any node |
| `add_node` | Insert a new node (Combinator, GroupWorkflow, etc.) |
| `remove_node` | Delete a node + auto-fix edge indices |
| `add_edge` | Connect two nodes |
| `remove_edge` | Disconnect two nodes |
| `list_workflows` | List all .bonsai files in workspace |
| `read_expression_code` | Read C# code from ExpressionTransform nodes |
| `set_expression_code` | Write C# code into ExpressionTransform nodes |
| `create_workflow` | Create a new empty .bonsai file with namespace declarations |
| `create_pipeline` | Create a linear pipeline (nodes + edges) in one call |

## Key Patterns

- Tools use `[McpServerToolType]` and `[McpServerTool]` attributes for auto-discovery
- DI: `BonsaiConfig`, `ErrorCollector`, `BonsaiProcess`, `WorkflowParser` are registered as singletons
- All diagnostic output goes to stderr (stdout is reserved for MCP protocol)
- `ErrorCollector` is a thread-safe ring buffer (default 100 entries)
- `BonsaiProcess` manages Bonsai.exe lifecycle with state tracking (Stopped/Starting/Running/Error)
- Generated C# nodes use Source<T> and Transform<TIn,TOut> base classes from Bonsai
