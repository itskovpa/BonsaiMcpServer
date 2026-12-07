# Bonsai MCP Server

Use a local MCP client to edit and run Bonsai workflows, write C# extensions, manage operator packages, and import Gallery examples. Bonsai-rx is a visual reactive programming framework for .NET. [Bonsai-rx](https://bonsai-rx.org/)

Version 2.1 uses C# SDK 2.4.1 over stdio. It supports per-request discovery on MCP `2026-07-28` and the initialization handshake on `2025-11-25`. [MCP specification](https://modelcontextprotocol.io/specification/2026-07-28) · [C# SDK](https://www.nuget.org/packages/ModelContextProtocol/2.4.1)

## Requirements

- Use Windows to execute Bonsai workflows. Install Bonsai 2.9.3 or restore its portable environment. The graph and C# file tools also work without a running Bonsai process. [Official Bonsai downloads](https://bonsai-rx.org/docs/) · [Portable environments](https://bonsai-rx.org/docs/articles/environments.html)
- The Windows x64 release includes .NET. To build from source, install the .NET 10 LTS SDK. A framework-dependent build runs on .NET 8 or .NET 10. [Download .NET](https://dotnet.microsoft.com/download/dotnet/10.0)
- Use an MCP client that can launch local stdio servers.

## Quick start

### 1. Get the server

Download the self-contained Windows x64 ZIP from [GitHub Releases](https://github.com/itskovpa/BonsaiMcpServer/releases/tag/v2.1.0). Follow [Connect Bonsai MCP](CONNECT.md) to add it to Codex or Claude Code and load the bundled skill.

To build the framework-dependent server from a clone, run the following.

```powershell
dotnet publish BonsaiMcpServer.csproj -c Release -o bin/publish
```

### 2. Connect a client

For a client that accepts `mcpServers` JSON, replace the three paths with the absolute paths on your machine. In clients with a configuration form, use the same command and arguments.

```json
{
  "mcpServers": {
    "bonsai": {
      "command": "dotnet",
      "args": [
        "C:/Tools/BonsaiMcpServer/BonsaiMcpServer.dll",
        "--bonsai-exe", "C:/Tools/Bonsai/Bonsai.exe",
        "--workspace", "C:/Experiments/Scratch"
      ]
    }
  }
}
```

Reconnect the client and call `get_status` to check the resolved paths. Use `list_workflows` to inspect that workspace. Running or reloading a workflow executes its operators and local C# with your Windows account's permissions. A workflow connected to hardware can start that hardware immediately.

### 3. Use the bundled skill

Codex discovers [`bonsai-bonvision`](.agents/skills/bonsai-bonvision/SKILL.md) under the checkout's `.agents/skills` directory. From a chat working in this checkout, invoke it as `$bonsai-bonvision` or ask for help with a Bonsai or BonVision workflow. Published server folders also carry the complete skill under `skills/bonsai-bonvision`. To use it in another repository, copy that folder into its `.agents/skills` directory. [Codex skill discovery](https://developers.openai.com/blog/skills-agents-sdk)

## Configuration

The server checks these locations in order.

1. The `--bonsai-exe` and `--workspace` command-line arguments.
2. The `BONSAI_EXE` and `BONSAI_WORKSPACE` environment variables.
3. `bonsai-mcp.json` in the working directory or beside the DLL. Source checkouts also look in sibling workspaces.
4. The first Bonsai installation the server finds and your user profile as the workspace. Set an explicit workspace to change where relative paths and default searches begin. Tools also accept absolute paths.

An example `bonsai-mcp.json` follows.

```json
{
  "BonsaiExePath": "C:/path/to/Bonsai.exe",
  "WorkspacePath": "C:/path/to/bonsai/workspace"
}
```

## MCP tools

### Process and errors

| Tool | Description |
|------|-------------|
| `run_workflow` | Start a `.bonsai` workflow file |
| `stop_workflow` | Stop the running Bonsai process |
| `get_status` | Check Bonsai process state and config |
| `get_errors` | Read recent Bonsai stdout, stderr, and process errors |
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

### Workflow graph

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

### Package manager and Gallery

| Tool | Description |
|------|-------------|
| `list_bonsai_packages` | List registered packages and whether their configured versions are on disk |
| `search_bonsai_packages` | Find operator packages on enabled feeds, with the latest matching version per source |
| `install_bonsai_package` | Install the specified version and resolve dependencies |
| `update_bonsai_package` | Update an installed package to the specified newer version |
| `uninstall_bonsai_package` | Remove a package that other installed packages do not require |
| `search_bonsai_gallery` | Find Gallery workflow packages on enabled feeds |
| `import_bonsai_gallery_example` | Extract a Gallery package into a new workspace folder |
| `open_bonsai_gallery` | Open the native Bonsai Gallery on the local Windows desktop |

Package tools use the Bonsai environment beside the configured `--bonsai-exe`. Initialize that environment in Bonsai before changing packages, and close its editor and running workflows before install, update, or removal. Use the official installer or package manager for changes to the editor and its core packages. When a package requires license acceptance, review its terms before passing `acceptLicense: true`. [Bonsai Package Manager](https://bonsai-rx.org/docs/articles/packages.html)

Gallery search and import work headlessly with configured feeds that offer Gallery packages. The first-party catalog is temporarily unavailable according to the Bonsai documentation. An import reports dependency requirements and leaves the example ready for inspection. Install its dependencies separately before running it. [Bonsai Gallery](https://bonsai-rx.org/docs/articles/gallery.html)

## Example prompts

- *"Run my Camera.bonsai workflow"*
- *"Create a transform node that converts frames to grayscale, applies a threshold, and finds contours"*
- *"Check for errors in Bonsai"*
- *"Create a source node that emits timestamps every second"*
- *"List my custom extensions"*
- *"Show me the graph structure of example.bonsai"*
- *"Change the COM port on the Device node to COM5"*
- *"Add a Timer node and connect it to the Merge node"*
- *"What expression code is in node 3?"*

## Bonsai compatibility

New workflows use the 2.9.3 version stamp. Editing an existing workflow preserves its stamp. In `create_pipeline`, use a wrapped operator such as `Combinator:rx:Timer` and a duration such as `PT1S` for its `DueTime`. Install operator packages such as Vision in the selected Bonsai environment before running workflows that use them. [Bonsai operator reference](https://bonsai-rx.org/docs/api/) · [Environment packages](https://bonsai-rx.org/docs/articles/environments.html)

Create C# nodes in the folder containing the workflow. The server writes scripts under `Extensions/` and creates a minimal `Extensions.csproj` when needed. Existing project references are preserved. For a workflow in a subfolder, pass that subfolder as `workspacePath` when creating its nodes. With `noEditor=true`, Bonsai runs in application mode, where a workflow with assigned visualizers can still open windows. [Scripting extensions](https://bonsai-rx.org/docs/articles/scripting-extensions.html) · [Bonsai command line](https://bonsai-rx.org/docs/articles/cli.html)

## Run the tests

The protocol suite uses Python's standard library and starts the published server in temporary workspaces. The Windows integration check uses the official C# MCP client and a restored Bonsai executable to compile two generated nodes and check the observed output values.

```powershell
dotnet publish BonsaiMcpServer.csproj -c Release -o bin/publish
python -m unittest discover -s tests -v
dotnet run --project tests/BonsaiSmoke -- bin/publish/BonsaiMcpServer.dll C:/Tools/Bonsai/Bonsai.exe
```

Set `BONSAI_MCP_PORTABLE_FIXTURE` to an initialized portable Bonsai 2.9.3 folder to run the package and Gallery integration tests. They copy the runtime into temporary folders and use a local test feed.

## Project structure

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
