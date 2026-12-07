using System.ComponentModel;
using BonsaiMcpServer.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public class ExtensionTools
{
    private readonly BonsaiConfig _config;
    private readonly BonsaiProcess _bonsai;

    public ExtensionTools(BonsaiConfig config, BonsaiProcess bonsai)
    {
        _config = config;
        _bonsai = bonsai;
    }

    [McpServerTool, Description("Reload Bonsai extensions. If a workflow is running, it will be stopped and restarted to pick up new/changed extensions.")]
    public async Task<string> reload_extensions()
    {
        var wasRunning = _bonsai.State == BonsaiState.Running;
        var workflowPath = _bonsai.CurrentWorkflowPath;
        var noEditor = _bonsai.CurrentNoEditor;

        if (wasRunning)
        {
            try
            {
                await _bonsai.StopWorkflow();
            }
            catch (BonsaiProcessException ex)
            {
                throw new McpException(ex.Message);
            }
            await Task.Delay(500);
        }

        var result = "Extensions reload triggered.";

        if (wasRunning && workflowPath != null)
        {
            string startResult;
            try
            {
                startResult = await _bonsai.StartWorkflow(workflowPath, noEditor);
            }
            catch (BonsaiProcessException ex)
            {
                throw new McpException(
                    $"Extensions reload triggered, but the workflow was stopped and could not be restarted: {ex.Message}");
            }
            result += $"\nWorkflow restarted: {startResult}";
        }
        else
        {
            result += "\nNo workflow was running. Extensions will be loaded on next workflow start.";
        }

        return result;
    }

    [McpServerTool, Description("List all .cs extension files in the Extensions folder of the specified workspace (or default workspace).")]
    public string list_extensions(
        [Description("Path to the workspace folder containing the Extensions directory. Defaults to configured workspace.")] string? workspacePath = null)
    {
        var extPath = _config.GetExtensionsPath(workspacePath);

        if (!Directory.Exists(extPath))
            throw new McpException($"Extensions directory not found: {extPath}");

        var files = Directory.GetFiles(extPath, "*.cs");

        if (files.Length == 0)
            return $"No .cs files found in: {extPath}";

        var lines = new List<string> { $"Extensions folder: {extPath}", $"Files ({files.Length}):", "" };

        foreach (var file in files.OrderBy(f => f))
        {
            var info = new FileInfo(file);
            lines.Add($"  {info.Name} ({info.Length} bytes, modified {info.LastWriteTime:yyyy-MM-dd HH:mm})");
        }

        return string.Join("\n", lines);
    }
}
