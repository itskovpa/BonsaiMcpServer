# Connect Bonsai MCP to Codex or Claude Code

## Extract the Windows ZIP

Download `BonsaiMcpServer-2.1.0-win-x64.zip` from the [GitHub release](https://github.com/itskovpa/BonsaiMcpServer/releases/tag/v2.1.0) and extract it to a folder such as `C:\Tools\BonsaiMcpServer`. Keep the files and subfolders together. The Windows x64 server includes its .NET runtime. For workflow execution, package management, and Gallery access, install or restore a separate Bonsai 2.9.3 environment. [Bonsai installation](https://bonsai-rx.org/docs/) · [Portable environments](https://bonsai-rx.org/docs/articles/environments.html)

Set these paths in PowerShell before running either client command.

```powershell
$server = 'C:\Tools\BonsaiMcpServer\BonsaiMcpServer.exe'
$bonsai = 'C:\Tools\Bonsai\Bonsai.exe'
$workspace = 'C:\Experiments\Scratch'
```

Use the `Bonsai.exe` for the environment you want to manage. Set `$workspace` to an existing folder where the client can read and write workflows.

## Codex

```powershell
codex mcp add bonsai -- "$server" --bonsai-exe "$bonsai" --workspace "$workspace"
codex mcp list
```

The Codex app shares this configuration with the CLI on the same host. You can also add a local stdio server from the app's MCP settings. Use `BonsaiMcpServer.exe` as the command and pass the same four arguments. [Codex MCP setup](https://developers.openai.com/codex/mcp)

To load the skill in a particular project, copy the ZIP's entire `skills/bonsai-bonvision` folder into that project's `.agents/skills/` directory. Open a chat in the project and invoke `$bonsai-bonvision`. [Codex skill discovery](https://developers.openai.com/blog/skills-agents-sdk)

## Claude Code

Open PowerShell in your project and run the following. The local scope keeps the entry in your own settings for that project.

```powershell
claude mcp add --transport stdio --scope local bonsai -- "$server" --bonsai-exe "$bonsai" --workspace "$workspace"
claude mcp list
```

Copy the entire `skills/bonsai-bonvision` folder into `.claude/skills/` in the project. Start Claude Code from the project and invoke `/bonsai-bonvision`. [Claude Code MCP setup](https://code.claude.com/docs/en/mcp) · [Claude Code skills](https://code.claude.com/docs/en/skills)

## Check the connection

In a new session, ask the client to call `get_status` and `list_bonsai_packages`. Check the executable and workspace shown in the results. Those tools can inspect the configuration without starting a workflow. A hardware-connected workflow can activate devices when you run it.

If Windows marks the embedded PowerShell helpers as downloaded files and blocks them, compare the ZIP's SHA-256 with the checksum on the release page. After verifying the download, right-click the ZIP in Explorer, choose **Properties**, select **Unblock** if present, and extract to a fresh folder.
