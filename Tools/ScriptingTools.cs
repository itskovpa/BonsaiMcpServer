using System.ComponentModel;
using BonsaiMcpServer.Core;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public class ScriptingTools
{
    private readonly BonsaiConfig _config;

    public ScriptingTools(BonsaiConfig config)
    {
        _config = config;
    }

    [McpServerTool, Description("Create a custom C# Source node that generates an observable sequence. Writes a .cs file to the Extensions folder. After creating, use reload_extensions to make it available in Bonsai.")]
    public string create_source_node(
        [Description("Class name for the source node (e.g. 'MyTimerSource'). Must be a valid C# identifier.")] string name,
        [Description("The output type of the observable (e.g. 'int', 'double', 'string', 'OpenCV.Net.Mat')")] string outputType,
        [Description("C# code for the body of the Generate() method. Must return IObservable<outputType>.")] string code,
        [Description("Description shown in Bonsai's node tooltip")] string? description = null,
        [Description("Path to workspace folder. Defaults to configured workspace.")] string? workspacePath = null)
    {
        if (!IsValidIdentifier(name))
            return $"Invalid class name: '{name}'. Must be a valid C# identifier.";

        _config.EnsureExtensionsDirectory(workspacePath);
        var filePath = Path.Combine(_config.GetExtensionsPath(workspacePath), $"{name}.cs");

        if (File.Exists(filePath))
            return $"File already exists: {filePath}. Use update_extension to modify it, or choose a different name.";

        var desc = description ?? $"Custom source node: {name}";
        var content = GenerateSourceTemplate(name, outputType, code, desc);

        File.WriteAllText(filePath, content);
        return $"Created source node '{name}' at: {filePath}\nOutput type: {outputType}\n\nUse reload_extensions to make it available in Bonsai.";
    }

    [McpServerTool, Description("Create a custom C# Transform node that processes an input observable and produces an output observable. Writes a .cs file to the Extensions folder.")]
    public string create_transform_node(
        [Description("Class name for the transform node (e.g. 'MyFilter'). Must be a valid C# identifier.")] string name,
        [Description("The input type (e.g. 'double', 'OpenCV.Net.Mat')")] string inputType,
        [Description("The output type (e.g. 'bool', 'string')")] string outputType,
        [Description("C# code for the body of the Process() method. The input parameter is 'source' of type IObservable<inputType>. Must return IObservable<outputType>.")] string code,
        [Description("Description shown in Bonsai's node tooltip")] string? description = null,
        [Description("Path to workspace folder. Defaults to configured workspace.")] string? workspacePath = null)
    {
        if (!IsValidIdentifier(name))
            return $"Invalid class name: '{name}'. Must be a valid C# identifier.";

        _config.EnsureExtensionsDirectory(workspacePath);
        var filePath = Path.Combine(_config.GetExtensionsPath(workspacePath), $"{name}.cs");

        if (File.Exists(filePath))
            return $"File already exists: {filePath}. Use update_extension to modify it, or choose a different name.";

        var desc = description ?? $"Custom transform node: {name}";
        var content = GenerateTransformTemplate(name, inputType, outputType, code, desc);

        File.WriteAllText(filePath, content);
        return $"Created transform node '{name}' at: {filePath}\nInput: {inputType} -> Output: {outputType}\n\nUse reload_extensions to make it available in Bonsai.";
    }

    [McpServerTool, Description("Read the contents of an existing extension .cs file from the Extensions folder.")]
    public string read_extension(
        [Description("Name of the extension (without .cs extension)")] string name,
        [Description("Path to workspace folder. Defaults to configured workspace.")] string? workspacePath = null)
    {
        var filePath = Path.Combine(_config.GetExtensionsPath(workspacePath), $"{name}.cs");

        if (!File.Exists(filePath))
            return $"Extension file not found: {filePath}";

        var content = File.ReadAllText(filePath);
        return $"File: {filePath}\n---\n{content}";
    }

    [McpServerTool, Description("Update an existing extension .cs file with new content. Overwrites the entire file.")]
    public string update_extension(
        [Description("Name of the extension (without .cs extension)")] string name,
        [Description("Complete new C# source code for the file")] string newCode,
        [Description("Path to workspace folder. Defaults to configured workspace.")] string? workspacePath = null)
    {
        var filePath = Path.Combine(_config.GetExtensionsPath(workspacePath), $"{name}.cs");

        if (!File.Exists(filePath))
            return $"Extension file not found: {filePath}. Use create_source_node or create_transform_node to create new extensions.";

        File.WriteAllText(filePath, newCode);
        return $"Updated extension: {filePath}\n\nUse reload_extensions to apply changes in Bonsai.";
    }

    [McpServerTool, Description("List all custom C# extension files in the Extensions folder.")]
    public string list_custom_nodes(
        [Description("Path to workspace folder. Defaults to configured workspace.")] string? workspacePath = null)
    {
        var extPath = _config.GetExtensionsPath(workspacePath);

        if (!Directory.Exists(extPath))
            return $"Extensions directory not found: {extPath}";

        var files = Directory.GetFiles(extPath, "*.cs");

        if (files.Length == 0)
            return $"No custom nodes found in: {extPath}";

        var lines = new List<string> { $"Custom nodes in: {extPath}", "" };

        foreach (var file in files.OrderBy(f => f))
        {
            var fileName = Path.GetFileNameWithoutExtension(file);
            var firstLine = File.ReadLines(file).FirstOrDefault() ?? "";
            var info = new FileInfo(file);
            lines.Add($"  {fileName} ({info.Length} bytes) - {firstLine.Trim()}");
        }

        return string.Join("\n", lines);
    }

    private static string GenerateSourceTemplate(string name, string outputType, string code, string description)
    {
        return "using Bonsai;\n"
            + "using System;\n"
            + "using System.ComponentModel;\n"
            + "using System.Linq;\n"
            + "using System.Reactive.Linq;\n"
            + "\n"
            + $"[Description(\"{EscapeString(description)}\")]\n"
            + $"public class {name} : Source<{outputType}>\n"
            + "{\n"
            + $"    public override IObservable<{outputType}> Generate()\n"
            + "    {\n"
            + $"        {code}\n"
            + "    }\n"
            + "}\n";
    }

    private static string GenerateTransformTemplate(string name, string inputType, string outputType, string code, string description)
    {
        return "using Bonsai;\n"
            + "using System;\n"
            + "using System.ComponentModel;\n"
            + "using System.Linq;\n"
            + "using System.Reactive.Linq;\n"
            + "\n"
            + $"[Description(\"{EscapeString(description)}\")]\n"
            + $"public class {name} : Transform<{inputType}, {outputType}>\n"
            + "{\n"
            + $"    public override IObservable<{outputType}> Process(IObservable<{inputType}> source)\n"
            + "    {\n"
            + $"        {code}\n"
            + "    }\n"
            + "}\n";
    }

    private static string EscapeString(string s)
    {
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static bool IsValidIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        if (!char.IsLetter(name[0]) && name[0] != '_')
            return false;
        return name.All(c => char.IsLetterOrDigit(c) || c == '_');
    }
}
