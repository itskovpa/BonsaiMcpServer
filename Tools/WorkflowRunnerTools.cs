using System.ComponentModel;
using BonsaiMcpServer.Core;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public class WorkflowRunnerTools
{
    private readonly BonsaiProcess _bonsai;

    public WorkflowRunnerTools(BonsaiProcess bonsai)
    {
        _bonsai = bonsai;
    }

    [McpServerTool, Description("Start a Bonsai workflow. Launches Bonsai.exe with the specified .bonsai file and begins execution. Set noEditor=true to run headless.")]
    public async Task<string> run_workflow(
        [Description("Absolute or relative path to the .bonsai workflow file")] string path,
        [Description("If true, run without the Bonsai editor GUI")] bool noEditor = false)
    {
        var fullPath = Path.GetFullPath(path);
        return await _bonsai.StartWorkflow(fullPath, noEditor);
    }

    [McpServerTool, Description("Stop the currently running Bonsai workflow. Sends close signal, then force-kills if needed.")]
    public async Task<string> stop_workflow()
    {
        return await _bonsai.StopWorkflow();
    }

    [McpServerTool, Description("Get the current status of the Bonsai process (running/stopped, PID, workflow path, config).")]
    public string get_status()
    {
        return _bonsai.GetStatus();
    }
}
