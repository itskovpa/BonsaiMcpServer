using System.ComponentModel;
using System.Text.Json;
using BonsaiMcpServer.Core;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public class ErrorMonitorTools
{
    private readonly ErrorCollector _errors;

    public ErrorMonitorTools(ErrorCollector errors)
    {
        _errors = errors;
    }

    [McpServerTool, Description("Get recent errors and log messages from Bonsai's stderr/stdout. Returns timestamped entries with severity levels (Error, Warning, Info).")]
    public string get_errors(
        [Description("Maximum number of recent entries to return (default 20)")] int count = 20,
        [Description("If true, only return Error-level entries")] bool errorsOnly = false)
    {
        var entries = errorsOnly ? _errors.GetErrorsOnly(count) : _errors.GetErrors(count);

        if (entries.Count == 0)
            return "No log entries captured yet.";

        var result = entries.Select(e => new
        {
            time = e.Timestamp.ToString("HH:mm:ss.fff"),
            level = e.Level,
            source = e.Source,
            message = e.Message
        });

        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Clear all captured log entries.")]
    public string clear_errors()
    {
        var count = _errors.Count;
        _errors.Clear();
        return $"Cleared {count} log entries.";
    }
}
