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

        // 1. Environment variables (highest priority)
        var envExe = Environment.GetEnvironmentVariable("BONSAI_EXE");
        Console.Error.WriteLine($"[bonsai-mcp] ENV BONSAI_EXE = '{envExe}'");
        if (!string.IsNullOrEmpty(envExe))
            config.BonsaiExePath = envExe;

        var envWorkspace = Environment.GetEnvironmentVariable("BONSAI_WORKSPACE");
        Console.Error.WriteLine($"[bonsai-mcp] ENV BONSAI_WORKSPACE = '{envWorkspace}'");
        if (!string.IsNullOrEmpty(envWorkspace))
            config.WorkspacePath = envWorkspace;

        // 2. Config file - check CWD, exe directory, and sibling directories
        var projectDir = AppContext.BaseDirectory;
        // Walk up from bin/Debug/net8.0 or bin/publish to find the project root
        var projectRoot = projectDir;
        for (int i = 0; i < 5; i++)
        {
            var parent = Path.GetDirectoryName(projectRoot);
            if (parent == null) break;
            projectRoot = parent;
            if (Directory.GetFiles(projectRoot, "*.csproj").Length > 0) break;
        }
        // The parent of the project root is the workspace parent (e.g., "Bonsai related devs")
        var workspaceParent = Path.GetDirectoryName(projectRoot) ?? projectRoot;

        var searchPaths = new List<string>
        {
            Path.Combine(Directory.GetCurrentDirectory(), ConfigFileName),
            Path.Combine(AppContext.BaseDirectory, ConfigFileName),
        };

        // Also search sibling directories for bonsai-mcp.json (e.g., Bonsai2.4/)
        if (Directory.Exists(workspaceParent))
        {
            foreach (var siblingDir in Directory.GetDirectories(workspaceParent))
            {
                var candidate = Path.Combine(siblingDir, ConfigFileName);
                if (!searchPaths.Contains(candidate))
                    searchPaths.Add(candidate);
            }
        }

        foreach (var configPath in searchPaths)
        {
            Console.Error.WriteLine($"[bonsai-mcp] Checking config: {configPath} (exists: {File.Exists(configPath)})");
            if (!File.Exists(configPath)) continue;

            try
            {
                var json = File.ReadAllText(configPath);
                var fileConfig = JsonSerializer.Deserialize<BonsaiConfig>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (fileConfig != null)
                {
                    Console.Error.WriteLine($"[bonsai-mcp] Loaded config from: {configPath}");
                    if (string.IsNullOrEmpty(config.BonsaiExePath) && !string.IsNullOrEmpty(fileConfig.BonsaiExePath))
                        config.BonsaiExePath = fileConfig.BonsaiExePath;
                    if (string.IsNullOrEmpty(config.WorkspacePath) && !string.IsNullOrEmpty(fileConfig.WorkspacePath))
                        config.WorkspacePath = fileConfig.WorkspacePath;
                    break;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[bonsai-mcp] Config parse error: {ex.Message}");
            }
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
