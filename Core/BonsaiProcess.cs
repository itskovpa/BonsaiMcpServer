using System.Diagnostics;

namespace BonsaiMcpServer.Core;

public enum BonsaiState
{
    Stopped,
    Starting,
    Running,
    Error
}

public class BonsaiProcess : IDisposable
{
    private readonly BonsaiConfig _config;
    private readonly ErrorCollector _errors;
    private Process? _process;
    private string? _currentWorkflowPath;

    public BonsaiState State { get; private set; } = BonsaiState.Stopped;
    public string? CurrentWorkflowPath => _currentWorkflowPath;
    public int? ProcessId => _process?.Id;

    public BonsaiProcess(BonsaiConfig config, ErrorCollector errors)
    {
        _config = config;
        _errors = errors;
    }

    public async Task<string> StartWorkflow(string workflowPath, bool noEditor = false)
    {
        if (_process != null && !_process.HasExited)
            return $"Bonsai is already running (PID: {_process.Id}) with workflow: {_currentWorkflowPath}. Stop it first.";

        if (!File.Exists(workflowPath))
            return $"Workflow file not found: {workflowPath}";

        if (!File.Exists(_config.BonsaiExePath))
            return $"Bonsai.exe not found at: {_config.BonsaiExePath}. Set BONSAI_EXE environment variable.";

        State = BonsaiState.Starting;
        _currentWorkflowPath = workflowPath;

        var args = $"\"{workflowPath}\" --start";
        if (noEditor)
            args += " --no-editor";

        var startInfo = new ProcessStartInfo
        {
            FileName = _config.BonsaiExePath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = noEditor,
            WorkingDirectory = Path.GetDirectoryName(workflowPath) ?? Directory.GetCurrentDirectory()
        };

        try
        {
            _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

            _process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    _errors.AddOutput(e.Data);
            };

            _process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    _errors.AddError(e.Data);
            };

            _process.Exited += (_, _) =>
            {
                State = _process.ExitCode == 0 ? BonsaiState.Stopped : BonsaiState.Error;
                if (_process.ExitCode != 0)
                    _errors.AddError($"Bonsai exited with code {_process.ExitCode}", "process");
            };

            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            await Task.Delay(1000);

            if (_process.HasExited)
            {
                State = BonsaiState.Error;
                return $"Bonsai exited immediately with code {_process.ExitCode}. Check get_errors for details.";
            }

            State = BonsaiState.Running;
            return $"Bonsai started (PID: {_process.Id}) with workflow: {workflowPath}";
        }
        catch (Exception ex)
        {
            State = BonsaiState.Error;
            _errors.AddError($"Failed to start Bonsai: {ex.Message}", "process");
            return $"Failed to start Bonsai: {ex.Message}";
        }
    }

    public async Task<string> StopWorkflow()
    {
        if (_process == null || _process.HasExited)
        {
            State = BonsaiState.Stopped;
            _process = null;
            _currentWorkflowPath = null;
            return "Bonsai is not running.";
        }

        var pid = _process.Id;

        try
        {
            _process.CloseMainWindow();
            var exited = await WaitForExitAsync(_process, TimeSpan.FromSeconds(5));

            if (!exited)
            {
                _process.Kill(entireProcessTree: true);
                await WaitForExitAsync(_process, TimeSpan.FromSeconds(3));
            }
        }
        catch (Exception ex)
        {
            _errors.AddError($"Error stopping Bonsai: {ex.Message}", "process");
        }
        finally
        {
            _process?.Dispose();
            _process = null;
            State = BonsaiState.Stopped;
        }

        var workflow = _currentWorkflowPath;
        _currentWorkflowPath = null;
        return $"Bonsai stopped (was PID: {pid}, workflow: {workflow})";
    }

    public string GetStatus()
    {
        if (_process == null || _process.HasExited)
        {
            State = BonsaiState.Stopped;
            return $"State: Stopped\nBonsai.exe: {_config.BonsaiExePath}\nWorkspace: {_config.WorkspacePath}";
        }

        return $"State: {State}\nPID: {_process.Id}\nWorkflow: {_currentWorkflowPath}\nBonsai.exe: {_config.BonsaiExePath}\nWorkspace: {_config.WorkspacePath}";
    }

    private static async Task<bool> WaitForExitAsync(Process process, TimeSpan timeout)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            await process.WaitForExitAsync(cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_process != null && !_process.HasExited)
        {
            try { _process.Kill(entireProcessTree: true); }
            catch { }
        }
        _process?.Dispose();
    }
}
