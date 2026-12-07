using System.ComponentModel;
using BonsaiMcpServer.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public class WorkflowRunnerTools
{
    private readonly BonsaiConfig _config;
    private readonly BonsaiProcess _bonsai;

    public WorkflowRunnerTools(BonsaiConfig config, BonsaiProcess bonsai)
    {
        _config = config;
        _bonsai = bonsai;
    }

    [McpServerTool, Description("Start a Bonsai workflow. Launches Bonsai.exe with the specified .bonsai file and begins execution. Set noEditor=true to run headless.")]
    public async Task<string> run_workflow(
        [Description("Absolute or relative path to the .bonsai workflow file")] string path,
        [Description("If true, run without the Bonsai editor GUI")] bool noEditor = false)
    {
        try
        {
            var fullPath = Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(_config.WorkspacePath, path));
            return await _bonsai.StartWorkflow(fullPath, noEditor);
        }
        catch (BonsaiProcessException ex)
        {
            throw new McpException(ex.Message);
        }
        catch (ArgumentException ex)
        {
            throw new McpException($"Invalid workflow path: {ex.Message}");
        }
        catch (NotSupportedException ex)
        {
            throw new McpException($"Invalid workflow path: {ex.Message}");
        }
    }

    [McpServerTool, Description("Stop the currently running Bonsai workflow. Sends close signal, then force-kills if needed.")]
    public async Task<string> stop_workflow()
    {
        try
        {
            return await _bonsai.StopWorkflow();
        }
        catch (BonsaiProcessException ex)
        {
            throw new McpException(ex.Message);
        }
    }

    [McpServerTool, Description("Get the current status of the Bonsai process (running/stopped, PID, workflow path, config).")]
    public string get_status()
    {
        return _bonsai.GetStatus();
    }
}
