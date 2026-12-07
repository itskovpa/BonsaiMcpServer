using System.Diagnostics;

namespace BonsaiMcpServer.Core;

public enum BonsaiState
{
    Stopped,
    Starting,
    Running,
    Error
}

public sealed class BonsaiProcessException : Exception
{
    public BonsaiProcessException(string message) : base(message) { }
}

public class BonsaiProcess : IDisposable
{
    private readonly BonsaiConfig _config;
    private readonly ErrorCollector _errors;
    private readonly object _stateLock = new();
    private Process? _process;
    private Process? _lastErrorLoggedProcess;
    private Process? _stoppingProcess;
    private string? _currentWorkflowPath;
    private string? _lastWorkflowPath;
    private string? _lastError;
    private int? _lastExitCode;
    private bool _currentNoEditor;

    public BonsaiState State { get; private set; } = BonsaiState.Stopped;
    public string? CurrentWorkflowPath => _currentWorkflowPath;
    public bool CurrentNoEditor => _currentNoEditor;

    public int? ProcessId
    {
        get
        {
            var process = _process;
            if (process == null || HasExited(process)) return null;
            try { return process.Id; }
            catch (InvalidOperationException) { return null; }
        }
    }

    public BonsaiProcess(BonsaiConfig config, ErrorCollector errors)
    {
        _config = config;
        _errors = errors;
    }

    public async Task<string> StartWorkflow(string workflowPath, bool noEditor = false)
    {
        if (_process != null)
        {
            if (!HasExited(_process))
                throw new BonsaiProcessException(
                    $"Bonsai is already running (PID: {_process.Id}) with workflow: {_currentWorkflowPath}. Stop it first.");

            SetExitedState(_process, _currentWorkflowPath, logError: true);
            _process.Dispose();
            _process = null;
        }

        if (!File.Exists(workflowPath))
            throw new BonsaiProcessException($"Workflow file not found: {workflowPath}");

        if (!File.Exists(_config.BonsaiExePath))
            throw new BonsaiProcessException(
                $"Bonsai.exe not found at: {_config.BonsaiExePath}. Set BONSAI_EXE environment variable.");

        State = BonsaiState.Starting;
        _currentWorkflowPath = workflowPath;
        _currentNoEditor = noEditor;
        _lastWorkflowPath = workflowPath;
        _lastError = null;
        _lastExitCode = null;

        var startInfo = new ProcessStartInfo
        {
            FileName = _config.BonsaiExePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = noEditor,
            WorkingDirectory = Path.GetDirectoryName(workflowPath) ?? Directory.GetCurrentDirectory()
        };

        // In Bonsai 2.9.3, --no-editor is application mode and starts the
        // workflow itself. --start is for editor mode.
        startInfo.ArgumentList.Add(workflowPath);
        startInfo.ArgumentList.Add(noEditor ? "--no-editor" : "--start");

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                _errors.AddOutput(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                _errors.AddError(e.Data);
        };
        process.Exited += (_, _) => SetExitedState(process, workflowPath, logError: true);
        _process = process;

        var started = false;
        try
        {
            started = process.Start();
            if (!started)
                throw new InvalidOperationException("The Bonsai process did not start.");

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await Task.Delay(TimeSpan.FromSeconds(1));

            if (HasExited(process))
            {
                process.WaitForExit(); // Drain redirected output before returning.
                var exitCode = process.ExitCode;
                SetExitedState(process, workflowPath, logError: true);
                ReleaseExitedProcess(process);

                if (exitCode == 0)
                    return $"Bonsai workflow completed (exit code: 0) with workflow: {workflowPath}";

                var message = $"Bonsai exited immediately with code {exitCode}. Check get_errors for details.";
                _lastError = message;
                State = BonsaiState.Error;
                throw new BonsaiProcessException(message);
            }

            lock (_stateLock)
            {
                if (ReferenceEquals(_process, process) && !HasExited(process))
                    State = BonsaiState.Running;
            }

            return $"Bonsai started (PID: {process.Id}) with workflow: {workflowPath}";
        }
        catch (BonsaiProcessException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var message = $"Failed to start Bonsai: {ex.Message}";
            _errors.AddError(message, "process");

            if (started && !HasExited(process))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    await WaitForExitAsync(process, TimeSpan.FromSeconds(3));
                }
                catch { }
            }

            lock (_stateLock)
            {
                if (ReferenceEquals(_process, process))
                    _process = null;
                _currentWorkflowPath = null;
                _currentNoEditor = false;
                _lastWorkflowPath = workflowPath;
                _lastError = message;
                _lastExitCode = null;
                State = BonsaiState.Error;
            }

            process.Dispose();
            throw new BonsaiProcessException(message);
        }
    }

    public async Task<string> StopWorkflow()
    {
        var process = _process;
        if (process == null || HasExited(process))
        {
            if (process != null)
            {
                SetExitedState(process, _currentWorkflowPath, logError: true);
                ReleaseExitedProcess(process);
            }

            _currentWorkflowPath = null;
            _currentNoEditor = false;
            if (State != BonsaiState.Error)
                State = BonsaiState.Stopped;
            return "Bonsai is not running.";
        }

        var pid = process.Id;
        var workflow = _currentWorkflowPath;
        _stoppingProcess = process;
        try
        {
            process.CloseMainWindow();
            var exited = await WaitForExitAsync(process, TimeSpan.FromSeconds(5));

            if (!exited && !HasExited(process))
            {
                process.Kill(entireProcessTree: true);
                exited = await WaitForExitAsync(process, TimeSpan.FromSeconds(3));
            }

            if (!exited && !HasExited(process))
                throw new InvalidOperationException("The process did not exit after force-kill.");
        }
        catch (Exception ex)
        {
            if (HasExited(process))
            {
                SetExitedState(process, workflow, logError: true);
                _stoppingProcess = null;
                ReleaseExitedProcess(process);
                return $"Bonsai stopped (was PID: {pid}, workflow: {workflow})";
            }

            _stoppingProcess = null;
            _errors.AddError($"Error stopping Bonsai: {ex.Message}", "process");
            throw new BonsaiProcessException($"Error stopping Bonsai: {ex.Message}");
        }

        process.WaitForExit();
        SetExitedState(process, workflow, logError: true);
        _stoppingProcess = null;
        ReleaseExitedProcess(process);
        return $"Bonsai stopped (was PID: {pid}, workflow: {workflow})";
    }

    public string GetStatus()
    {
        var process = _process;
        if (process == null || HasExited(process))
        {
            if (process != null)
                SetExitedState(process, _currentWorkflowPath, logError: true);

            if (State == BonsaiState.Error)
            {
                var exitCode = _lastExitCode.HasValue ? $"\nExit code: {_lastExitCode}" : "";
                var workflow = _lastWorkflowPath != null ? $"\nWorkflow: {_lastWorkflowPath}" : "";
                var error = _lastError != null ? $"\nError: {_lastError}" : "";
                return $"State: Error{exitCode}{workflow}{error}\nBonsai.exe: {_config.BonsaiExePath}\nWorkspace: {_config.WorkspacePath}";
            }

            return $"State: Stopped\nBonsai.exe: {_config.BonsaiExePath}\nWorkspace: {_config.WorkspacePath}";
        }

        return $"State: {State}\nPID: {process.Id}\nWorkflow: {_currentWorkflowPath}\nBonsai.exe: {_config.BonsaiExePath}\nWorkspace: {_config.WorkspacePath}";
    }

    private void SetExitedState(Process process, string? workflowPath, bool logError)
    {
        int exitCode;
        try
        {
            if (!HasExited(process)) return;
            exitCode = process.ExitCode;
        }
        catch (InvalidOperationException) { return; }

        var shouldLogError = false;
        lock (_stateLock)
        {
            var stoppedIntentionally = ReferenceEquals(_stoppingProcess, process);
            if (logError && exitCode != 0 && !stoppedIntentionally && !ReferenceEquals(_lastErrorLoggedProcess, process))
            {
                _lastErrorLoggedProcess = process;
                shouldLogError = true;
            }

            if (ReferenceEquals(_process, process))
            {
                _lastExitCode = exitCode;
                _lastWorkflowPath = workflowPath ?? _lastWorkflowPath;
                _lastError = exitCode == 0 || stoppedIntentionally
                    ? null
                    : $"Bonsai exited with code {exitCode}. Check get_errors for details.";
                State = exitCode == 0 || stoppedIntentionally ? BonsaiState.Stopped : BonsaiState.Error;
            }
        }

        if (shouldLogError)
            _errors.AddError($"Bonsai exited with code {exitCode}", "process");
    }

    private void ReleaseExitedProcess(Process process)
    {
        if (ReferenceEquals(_process, process))
        {
            _process = null;
            _currentWorkflowPath = null;
                _currentNoEditor = false;
        }

        process.Dispose();
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; }
        catch (ObjectDisposedException) { return true; }
        catch (InvalidOperationException) { return true; }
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
        if (_process != null && !HasExited(_process))
        {
            try { _process.Kill(entireProcessTree: true); }
            catch { }
        }

        _process?.Dispose();
    }
}
