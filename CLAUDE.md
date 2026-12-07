# Bonsai MCP Server

MCP server for editing and running Bonsai-rx workflows from a local client. [Bonsai-rx](https://bonsai-rx.org/)

## Project structure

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

## Runtime and protocol

- .NET 8.0 console app
- `ModelContextProtocol` NuGet v2.4.1 (official C# MCP SDK), current wire revision `2026-07-28`
- `Microsoft.Extensions.Hosting` for DI and lifecycle
- Newline-delimited JSON over stdio

## Build and run

```bash
# Build
cd BonsaiMcpServer
dotnet build

# Publish the framework-dependent application
dotnet publish -c Release -o bin/publish

# Run directly
dotnet run --project BonsaiMcpServer.csproj
```

## Configuration

The server checks settings in this order.

1. CLI arguments `--bonsai-exe` and `--workspace`
2. Environment variables `BONSAI_EXE` and `BONSAI_WORKSPACE`
3. `bonsai-mcp.json` in the working directory, beside the DLL, or in a sibling workspace of a source checkout
4. Auto-detected Bonsai installation and the user profile

An example `bonsai-mcp.json` follows.

```json
{
  "BonsaiExePath": "C:/path/to/Bonsai64.exe",
  "WorkspacePath": "C:/path/to/bonsai/workspace"
}
```

## Client configuration

The README shows a local stdio client configuration with explicit paths to the DLL, Bonsai executable and workspace.

## MCP tools

### Process and errors

| Tool | Description |
|------|-------------|
| `run_workflow` | Start a .bonsai workflow file |
| `stop_workflow` | Stop the running Bonsai process |
| `get_status` | Check Bonsai process state |
| `get_errors` | Get recent errors/logs from Bonsai |
| `clear_errors` | Clear the error buffer |

### Extensions

| Tool | Description |
|------|-------------|
| `reload_extensions` | Reload C# extensions (restarts workflow) |
| `list_extensions` | List .cs files in Extensions folder |
| `create_source_node` | Generate a C# Source<T> node |
| `create_transform_node` | Generate a C# Transform<TIn,TOut> node |
| `read_extension` | Read an extension .cs file |
| `update_extension` | Update an extension .cs file |
| `list_custom_nodes` | List custom node files |

### Workflow graph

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

The [README](README.md) lists the package and Gallery tools.

## Implementation notes

- Tools use `[McpServerToolType]` and `[McpServerTool]` attributes for auto-discovery
- The host registers `BonsaiConfig`, `ErrorCollector`, `BonsaiProcess`, and `WorkflowParser` as singletons.
- All diagnostic output goes to stderr (stdout is reserved for MCP protocol)
- `ErrorCollector` is a thread-safe ring buffer (default 100 entries)
- `BonsaiProcess` manages Bonsai.exe lifecycle with state tracking (Stopped/Starting/Running/Error)
- Generated C# nodes use Source<T> and Transform<TIn,TOut> base classes from Bonsai
- `PackageTools` and `GalleryTools` use the configured Bonsai environment and its enabled package sources. The Windows PowerShell bridge invokes the package-management APIs bundled with Bonsai.exe.
