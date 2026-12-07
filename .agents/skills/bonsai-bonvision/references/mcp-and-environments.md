# Bonsai MCP and environments

## Identify the runtime

Bonsai and the stdio MCP server run as separate processes. The MCP targets .NET 8 and can roll forward to a supported newer runtime. Point `--bonsai-exe` to the Windows Bonsai environment you intend to use. `--workspace` sets the base for relative workflow paths and Gallery imports. If the project has its own portable bootstrapper, check which environment Bonsai selects before running a workflow. [Install Bonsai](https://bonsai-rx.org/docs/) · [Portable environments](https://bonsai-rx.org/docs/articles/environments.html)

`Bonsai.config` records package and assembly registration, and `NuGet.config` identifies configured feeds. Pin package versions and retain the manifests, workflow dependencies, and referenced assets alongside the project. Operator packages can have their own versions independent of the Bonsai editor. For example, the tested environment paired Bonsai 2.9.3 with BonVision 0.12.0, Bonsai.Shaders 0.27.1, and Bonsai.Scripting.Expressions 2.10.0. Use the actual installed versions before choosing XML names and properties.

## Choose the MCP tools

| Job | Practical sequence |
|---|---|
| Inspect or debug | `get_status` → `list_bonsai_packages` → `read_workflow` → `get_node`. Dotted node indices address nested nodes. |
| Generate a small standard graph | `create_pipeline` accepts a JSON array encoded as a string. Use `create_workflow`, `add_node`, and `add_edge` when a graph branches. Keep edge labels ordered for operators with two or more inputs. |
| Edit an existing graph | Start from a copy, inspect before mutating, change the narrow property or connection, then read the result. Inspect the XML directly for attributes, embedded includes, nested graph creation, complex properties, namespace aliases, and other features the tool schema cannot express. |
| Run a finite, software-only graph | `run_workflow` with `noEditor: true`, then `get_status` and `get_errors`. A successful start is followed by observed output and completion. Call `stop_workflow` for a run you start that does not terminate itself. |
| Manage packages | `search_bonsai_packages` lists the latest match per source. Pass exact IDs and versions to `install_bonsai_package` or `update_bonsai_package`. Stop Bonsai processes using the selected environment before a mutation. Review a required license before passing `acceptLicense: true`. Check registered versions afterward. |
| Import Gallery content | `search_bonsai_gallery` filters enabled feeds for Gallery packages. `import_bonsai_gallery_example` copies the selected package's example into a new workspace folder and reports dependencies. Install those dependencies and inspect the graph before executing it. `open_bonsai_gallery` opens the desktop dialog. The first-party catalog was temporarily unavailable when checked. |

[Bonsai package manager](https://bonsai-rx.org/docs/articles/packages.html) · [Bonsai Gallery](https://bonsai-rx.org/docs/articles/gallery.html)

The local server uses newline-delimited stdio. With a raw MCP client on protocol `2026-07-28`, include protocol version and client capabilities in the request's `params._meta`; use `server/discover` for up-front discovery. Older clients can negotiate through the `2025-11-25` initialization flow. Prefer an SDK client to hand-written JSON-RPC for routine calls. Inspect `isError` on a tool result as well as top-level JSON-RPC errors. [MCP 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28)

## Smoke check without hardware

In an initialized environment containing Bonsai.System, pass the following fields to `create_pipeline` in a scratch workspace. The `nodes` field is a JSON string.

```json
{
  "path": "TimerProbe.bonsai",
  "nodes": "[{\"type\":\"Combinator:rx:Timer\",\"properties\":{\"DueTime\":\"PT0.05S\",\"Period\":\"PT0.05S\"}},{\"type\":\"Combinator:rx:Take\",\"properties\":{\"Count\":\"3\"}},{\"type\":\"Combinator:io:WriteLine\"}]"
}
```

Read the graph back and check for three nodes and two edges. Run it in application mode, wait for the process to finish, and check that stdout contains `0`, `1`, and `2` in that order.

If the MCP is unavailable, the official CLI uses `Bonsai.exe workflow.bonsai --no-editor` for application mode, which can still display windows. `--start` starts with the editor. `-p NAME=VALUE` sets an externalized property in the CLI, and `--export-image FILE.png` saves the graph for review. [Bonsai CLI](https://bonsai-rx.org/docs/articles/cli.html)

## Check graph construction before starting a device

For a trusted workflow and its initialized Bonsai 2.9 desktop environment, the bundled [Test-BonsaiGraph.ps1](../scripts/Test-BonsaiGraph.ps1) deserializes and builds the graph using that environment's assembly registrations without subscribing to the resulting stream. This check covers installed operators. Validate local C# extensions through Bonsai's normal compilation in an isolated environment. Run the helper in a fresh Windows PowerShell process and load trusted packages because user-defined operators can run code while building an expression.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Test-BonsaiGraph.ps1 -BonsaiExe 'C:\Bonsai\Bonsai.exe' -Workflow 'C:\Experiment\Workflow.bonsai'
```

For runtime checks, replace external sources with finite fixtures or recorded input and replace output side effects with observable test sinks. Exercise ordinary events, empty detections, out-of-order or dropped data, and stop behavior when relevant. Only then validate using authorized hardware and the apparatus's physical timing reference.
