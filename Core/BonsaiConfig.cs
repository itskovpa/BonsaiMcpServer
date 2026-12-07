using System.Text.Json;

namespace BonsaiMcpServer.Core;

public class BonsaiConfig
{
    private const string ConfigFileName = "bonsai-mcp.json";

    public string BonsaiExePath { get; set; } = "";
    public string WorkspacePath { get; set; } = "";

    public static BonsaiConfig Load(string? executable = null, string? workspace = null)
    {
        var config = new BonsaiConfig
        {
            BonsaiExePath = executable ?? Environment.GetEnvironmentVariable("BONSAI_EXE") ?? "",
            WorkspacePath = workspace ?? Environment.GetEnvironmentVariable("BONSAI_WORKSPACE") ?? ""
        };
        if (config.BonsaiExePath.Length > 0 && config.WorkspacePath.Length > 0)
            return config;

        foreach (var configPath in ConfigPaths())
        {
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

    private static IEnumerable<string> ConfigPaths()
    {
        yield return Path.Combine(Directory.GetCurrentDirectory(), ConfigFileName);
        yield return Path.Combine(AppContext.BaseDirectory, ConfigFileName);

        // Source checkouts historically allowed a config in a sibling workspace.
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && directory != null; i++, directory = directory.Parent)
        {
            if (!File.Exists(Path.Combine(directory.FullName, "BonsaiMcpServer.csproj"))) continue;
            if (directory.Parent != null)
                foreach (var sibling in directory.Parent.EnumerateDirectories())
                    yield return Path.Combine(sibling.FullName, ConfigFileName);
            yield break;
        }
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
        var directory = workspacePath ?? WorkspacePath;
        Directory.CreateDirectory(GetExtensionsPath(directory));
        var project = Path.Combine(directory, "Extensions.csproj");
        if (File.Exists(project)) return;

        // Bonsai's script compiler looks for this project next to the workflow.
        // Publish it as a complete file without replacing an existing project.
        var temporary = Path.Combine(directory, $"Extensions.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net472</TargetFramework>
                    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                  </PropertyGroup>
                  <ItemGroup>
                    <Compile Include="Extensions/**/*.cs" />
                    <PackageReference Include="Bonsai.Core" Version="2.9.3" />
                  </ItemGroup>
                </Project>
                """);
            try { File.Move(temporary, project); }
            catch (IOException) when (File.Exists(project)) { }
        }
        finally { File.Delete(temporary); }
    }
}
