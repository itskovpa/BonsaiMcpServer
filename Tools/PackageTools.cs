using System.ComponentModel;
using BonsaiMcpServer.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public sealed class PackageTools(BonsaiPackageBackend backend)
{
    [McpServerTool(ReadOnly = true), Description("List packages registered in the selected Bonsai.exe environment and report which package versions are present on disk.")]
    public async Task<string> list_bonsai_packages(CancellationToken cancellationToken) =>
        (await backend.RunAsync("list", new { }, cancellationToken)).GetRawText();

    [McpServerTool(ReadOnly = true), Description("Search enabled NuGet feeds for Bonsai operator packages. Uses the selected Bonsai environment's configured sources.")]
    public async Task<string> search_bonsai_packages(
        [Description("Package name or search terms. An empty string lists the first results.")] string query,
        [Description("Optional name of an enabled package source in NuGet.config.")] string? source = null,
        bool includePrerelease = false, int limit = 20, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 100)
            throw new McpException("Limit must be between 1 and 100.");
        return (await backend.RunAsync("search", new { query, source, includePrerelease, limit }, cancellationToken)).GetRawText();
    }

    [McpServerTool, Description("Install an exact package version and its dependencies with Bonsai's native package manager. Adds assemblies to the selected environment. Stop that environment's editor and workflows first.")]
    public Task<string> install_bonsai_package(string packageId, string version,
        [Description("Accept any required package licenses only after reviewing their terms.")] bool acceptLicense = false,
        CancellationToken cancellationToken = default) =>
        ChangePackageAsync("install", packageId, version, acceptLicense, cancellationToken);

    [McpServerTool, Description("Update an installed operator package to a specified newer version with Bonsai's native package manager. Stop that environment's editor and workflows first.")]
    public Task<string> update_bonsai_package(string packageId, string version,
        [Description("Accept any required package licenses only after reviewing their terms.")] bool acceptLicense = false,
        CancellationToken cancellationToken = default) =>
        ChangePackageAsync("update", packageId, version, acceptLicense, cancellationToken);

    [McpServerTool, Description("Uninstall a package from the selected Bonsai environment. Packages required by other installed packages are protected. Stop that environment's editor and workflows first.")]
    public Task<string> uninstall_bonsai_package(string packageId, CancellationToken cancellationToken = default) =>
        ChangePackageAsync("uninstall", packageId, null, false, cancellationToken);

    private async Task<string> ChangePackageAsync(string operation, string packageId, string? version,
        bool acceptLicense, CancellationToken cancellationToken)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(packageId, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z"))
            throw new McpException("Use an exact NuGet package ID.");
        var result = await backend.RunAsync(operation, new { packageId, version, acceptLicense }, cancellationToken);
        return result.GetRawText();
    }
}
