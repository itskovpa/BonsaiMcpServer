namespace BonsaiMcpServer.Core;

public class ErrorEntry
{
    public DateTime Timestamp { get; set; }
    public string Level { get; set; } = "Error";
    public string Message { get; set; } = "";
    public string Source { get; set; } = "stderr";
}

public class ErrorCollector
{
    private readonly object _lock = new();
    private readonly LinkedList<ErrorEntry> _errors = new();
    private readonly int _maxEntries;

    public ErrorCollector(int maxEntries = 100)
    {
        _maxEntries = maxEntries;
    }

    public void AddError(string message, string source = "stderr", string level = "Error")
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        lock (_lock)
        {
            _errors.AddLast(new ErrorEntry
            {
                Timestamp = DateTime.UtcNow,
                Level = level,
                Message = message.Trim(),
                Source = source
            });

            while (_errors.Count > _maxEntries)
                _errors.RemoveFirst();
        }
    }

    public void AddOutput(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        var lower = message.ToLowerInvariant();
        string level;
        if (lower.Contains("error") || lower.Contains("exception") || lower.Contains("failed"))
            level = "Error";
        else if (lower.Contains("warning") || lower.Contains("warn"))
            level = "Warning";
        else
            level = "Info";

        AddError(message, "stdout", level);
    }

    public List<ErrorEntry> GetErrors(int? count = null)
    {
        lock (_lock)
        {
            var entries = _errors.ToList();
            if (count.HasValue && count.Value > 0)
                entries = entries.TakeLast(count.Value).ToList();
            return entries;
        }
    }

    public List<ErrorEntry> GetErrorsOnly(int? count = null)
    {
        lock (_lock)
        {
            var entries = _errors.Where(e => e.Level == "Error").ToList();
            if (count.HasValue && count.Value > 0)
                entries = entries.TakeLast(count.Value).ToList();
            return entries;
        }
    }

    public int Count
    {
        get { lock (_lock) return _errors.Count; }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _errors.Clear();
        }
    }
}
