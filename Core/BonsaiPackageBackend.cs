using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ModelContextProtocol;

namespace BonsaiMcpServer.Core;

public sealed class BonsaiPackageBackend(BonsaiConfig config)
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public string ExecutablePath
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                throw new McpException("Bonsai package and Gallery operations require Windows.");

            var executable = Path.GetFullPath(config.BonsaiExePath);
            if (!File.Exists(executable))
                throw new McpException("Set --bonsai-exe or BONSAI_EXE to the Bonsai.exe for the intended environment.");
            return executable;
        }
    }

    public async Task<JsonElement> RunAsync(string operation, object arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var executable = ExecutablePath;
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
            "-File", Path.Combine(AppContext.BaseDirectory, "Scripts", "BonsaiPackages.ps1") })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new McpException("Could not start the Bonsai package helper.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { executable, operation, arguments }));
        process.StandardInput.Close();

        // Let Bonsai complete an in-flight package transaction if the client disconnects.
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        try { await process.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            throw new McpException("Bonsai package operation timed out. Check the selected environment before retrying.");
        }

        var output = await stdout;
        var errors = await stderr;
        if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(output))
            throw new McpException($"Bonsai package helper failed: {errors.Trim()}");

        try
        {
            using var response = JsonDocument.Parse(output);
            if (response.RootElement.TryGetProperty("error", out var error))
                throw new McpException(error.GetString() ?? "Bonsai package operation failed.");
            return response.RootElement.GetProperty("result").Clone();
        }
        catch (JsonException)
        {
            throw new McpException($"The Bonsai package helper returned an invalid response. {errors.Trim()}");
        }
    }
}
