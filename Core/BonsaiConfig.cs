using System.Text.Json;

namespace BonsaiMcpServer.Core;

public class BonsaiConfig
{
    private const string ConfigFileName = "bonsai-mcp.json";

    public string BonsaiExePath { get; set; } = "";
    public string WorkspacePath { get; set; } = "";

    public static BonsaiConfig Load()
    {
        var config = new BonsaiConfig();

        var envExe = Environment.GetEnvironmentVariable("BONSAI_EXE");
        if (!string.IsNullOrEmpty(envExe))
            config.BonsaiExePath = envExe;

        var envWorkspace = Environment.GetEnvironmentVariable("BONSAI_WORKSPACE");
        if (!string.IsNullOrEmpty(envWorkspace))
            config.WorkspacePath = envWorkspace;

        var configPath = Path.Combine(Directory.GetCurrentDirectory(), ConfigFileName);
        if (File.Exists(configPath))
        {
            try
            {
                var json = File.ReadAllText(configPath);
                var fileConfig = JsonSerializer.Deserialize<BonsaiConfig>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (fileConfig != null)
                {
                    if (string.IsNullOrEmpty(config.BonsaiExePath) && !string.IsNullOrEmpty(fileConfig.BonsaiExePath))
                        config.BonsaiExePath = fileConfig.BonsaiExePath;
                    if (string.IsNullOrEmpty(config.WorkspacePath) && !string.IsNullOrEmpty(fileConfig.WorkspacePath))
                        config.WorkspacePath = fileConfig.WorkspacePath;
                }
            }
            catch { }
        }

        if (string.IsNullOrEmpty(config.BonsaiExePath))
            config.BonsaiExePath = FindBonsaiExe();

        if (string.IsNullOrEmpty(config.WorkspacePath))
            config.WorkspacePath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return config;
    }

    private static string FindBonsaiExe()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bonsai", "Bonsai.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bonsai", "Bonsai64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Bonsai", "Bonsai.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Bonsai", "Bonsai.exe"),
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        var pathDirs = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator) ?? [];
        foreach (var dir in pathDirs)
        {
            var candidate = Path.Combine(dir, "Bonsai.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        return "Bonsai.exe";
    }

    public string GetExtensionsPath(string? workspacePath = null)
    {
        var basePath = workspacePath ?? WorkspacePath;
        return Path.Combine(basePath, "Extensions");
    }

    public void EnsureExtensionsDirectory(string? workspacePath = null)
    {
        var extPath = GetExtensionsPath(workspacePath);
        if (!Directory.Exists(extPath))
            Directory.CreateDirectory(extPath);
    }
}
