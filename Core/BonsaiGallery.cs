using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace BonsaiMcpServer.Core;

public static partial class BonsaiGallery
{
    private static readonly Regex FolderNamePattern = FolderNameRegex();
    private static readonly Regex ReservedWindowsNamePattern = ReservedWindowsNameRegex();

    public static (string WorkspacePath, string DestinationPath) ResolveNewExampleDirectory(
        string workspacePath,
        string folderName)
    {
        if (string.IsNullOrWhiteSpace(workspacePath))
            throw new McpException("The configured workspace path is invalid.");

        if (string.IsNullOrWhiteSpace(folderName)
            || folderName is "." or ".."
            || !FolderNamePattern.IsMatch(folderName)
            || folderName.EndsWith(' ') || folderName.EndsWith('.')
            || ReservedWindowsNamePattern.IsMatch(folderName))
        {
            throw new McpException("Choose a simple folder name without path separators or reserved Windows names.");
        }

        string workspace;
        try
        {
            workspace = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspacePath));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            throw new McpException($"The configured workspace path is invalid: {ex.Message}");
        }
        if (!Directory.Exists(workspace))
            throw new McpException($"Configured workspace folder does not exist: {workspace}");

        var destination = Path.GetFullPath(Path.Combine(workspace, folderName));
        var parent = Path.GetDirectoryName(destination);
        if (!string.Equals(parent, workspace, StringComparison.OrdinalIgnoreCase))
            throw new McpException("The Gallery example must be created directly inside the configured workspace.");

        if (Directory.Exists(destination) || File.Exists(destination))
            throw new McpException($"The workspace folder already exists: {destination}");

        return (workspace, destination);
    }

    [GeneratedRegex(@"\A[\p{L}\p{N}_][\p{L}\p{N}_. -]{0,79}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FolderNameRegex();

    [GeneratedRegex(@"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\..*)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedWindowsNameRegex();
}
