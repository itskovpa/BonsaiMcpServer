using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using BonsaiMcpServer.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public sealed class GalleryTools(BonsaiConfig config, BonsaiPackageBackend backend)
{
    private static readonly Regex PackageIdPattern = new(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z", RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new(@"\A[0-9A-Za-z][0-9A-Za-z.+-]{0,99}\z", RegexOptions.CultureInvariant);

    [McpServerTool(ReadOnly = true), Description("Search enabled package sources for Bonsai Gallery example packages. Uses the selected Bonsai environment's configured NuGet sources and filters for the native BonsaiGallery package type.")]
    public async Task<string> search_bonsai_gallery(
        [Description("Package name or search terms. An empty string lists the first results.")] string query,
        [Description("Optional name of an enabled package source in the selected Bonsai environment's NuGet.config.")] string? source = null,
        bool includePrerelease = false,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query)) query = string.Empty;
        if (query.Length > 256)
            throw new McpException("Gallery search text must be 256 characters or fewer.");
        if (limit is < 1 or > 100)
            throw new McpException("Limit must be between 1 and 100.");

        var result = await backend.RunAsync("gallery_search", new { query, source, includePrerelease, limit }, cancellationToken);
        return result.GetRawText();
    }

    [McpServerTool, Description("Copy a Gallery package's default example workflow and its bundled content into a new folder directly inside the configured workspace. This does not install package dependencies or open/run the workflow.")]
    public async Task<string> import_bonsai_gallery_example(
        [Description("Exact Gallery package ID.")] string packageId,
        [Description("Exact Gallery package version, such as 1.2.3.")] string version,
        [Description("Name for a new direct child folder of the configured workspace. The workflow entry point will be renamed to <folderName>.bonsai.")] string folderName,
        [Description("Optional name of an enabled package source in the selected Bonsai environment's NuGet.config.")] string? source = null,
        CancellationToken cancellationToken = default)
    {
        if (!PackageIdPattern.IsMatch(packageId ?? string.Empty))
            throw new McpException("Use an exact NuGet package ID.");
        if (!VersionPattern.IsMatch(version ?? string.Empty))
            throw new McpException("Use an exact NuGet package version.");

        var (workspacePath, destinationPath) = BonsaiGallery.ResolveNewExampleDirectory(config.WorkspacePath, folderName);
        var result = await backend.RunAsync("gallery_import", new
        {
            packageId,
            version,
            source,
            folderName,
            workspacePath,
            destinationPath
        }, cancellationToken);
        return result.GetRawText();
    }

    [McpServerTool, Description("Open Bonsai's official Gallery dialog for the selected Bonsai.exe environment. This opens the UI only; it does not install, copy, or run a workflow.")]
    public string open_bonsai_gallery()
    {
        var executable = backend.ExecutablePath;
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = true
        };
        startInfo.ArgumentList.Add("--gallery");

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new McpException("Could not start Bonsai's Gallery dialog.");
            return JsonSerializer.Serialize(new { opened = true, processId = process.Id, executable });
        }
        catch (Win32Exception ex)
        {
            throw new McpException($"Could not open Bonsai's Gallery dialog: {ex.Message}");
        }
    }
}
