using System.ComponentModel;
using System.Text.Json;
using BonsaiMcpServer.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public class ScriptingTools
{
    private readonly BonsaiConfig _config;
    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach",
        "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace",
        "new", "null", "object", "operator", "out", "override", "params", "private", "protected", "public",
        "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
        "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe",
        "ushort", "using", "virtual", "void", "volatile", "while", "__arglist", "__makeref", "__reftype",
        "__refvalue", "add", "alias", "ascending", "async", "await", "by", "descending", "dynamic", "equals",
        "from", "get", "global", "group", "into", "join", "let", "nameof", "on", "orderby", "partial",
        "remove", "select", "set", "value", "var", "when", "where", "yield"
    };

    public ScriptingTools(BonsaiConfig config)
    {
        _config = config;
    }

    [McpServerTool, Description("Create a custom C# Source<T> node that generates an observable sequence. Writes a C# 5-compatible .cs file to the workflow folder's Extensions directory. Set workspacePath to the folder containing the workflow and Extensions.csproj; it defaults to the configured workspace. After creating, use reload_extensions to make it available in Bonsai.")]
    public string create_source_node(
        [Description("Class name for the source node (e.g. 'MyTimerSource'). Must be a valid C# identifier.")] string name,
        [Description("The output type of the observable (e.g. 'int', 'double', 'string', 'OpenCV.Net.Mat')")] string outputType,
        [Description("C# code for the body of the Generate() method. Must return IObservable<outputType>.")] string code,
        [Description("Description shown in Bonsai's node tooltip")] string? description = null,
        [Description("Workflow folder containing Extensions and Extensions.csproj. Defaults to the configured workspace.")] string? workspacePath = null)
    {
        if (!IsValidIdentifier(name))
            throw new McpException($"Invalid class name: '{name}'. Must be a valid non-keyword C# identifier.");

        _config.EnsureExtensionsDirectory(workspacePath);
        var filePath = Path.Combine(_config.GetExtensionsPath(workspacePath), $"{name}.cs");

        if (File.Exists(filePath))
            throw new McpException($"File already exists: {filePath}. Use update_extension to modify it, or choose a different name.");

        var desc = description ?? $"Custom source node: {name}";
        var content = GenerateSourceTemplate(name, outputType, code, desc);

        File.WriteAllText(filePath, content);
        return $"Created source node '{name}' at: {filePath}\nOutput type: {outputType}\n\nUse reload_extensions to make it available in Bonsai.";
    }

    [McpServerTool, Description("Create a custom C# Transform<TSource, TResult> node that processes an input observable and produces an output observable. Writes a C# 5-compatible .cs file to the workflow folder's Extensions directory. Set workspacePath to the folder containing the workflow and Extensions.csproj; it defaults to the configured workspace.")]
    public string create_transform_node(
        [Description("Class name for the transform node (e.g. 'MyFilter'). Must be a valid C# identifier.")] string name,
        [Description("The input type (e.g. 'double', 'OpenCV.Net.Mat')")] string inputType,
        [Description("The output type (e.g. 'bool', 'string')")] string outputType,
        [Description("C# code for the body of the Process() method. The input parameter is 'source' of type IObservable<inputType>. Must return IObservable<outputType>.")] string code,
        [Description("Description shown in Bonsai's node tooltip")] string? description = null,
        [Description("Workflow folder containing Extensions and Extensions.csproj. Defaults to the configured workspace.")] string? workspacePath = null)
    {
        if (!IsValidIdentifier(name))
            throw new McpException($"Invalid class name: '{name}'. Must be a valid non-keyword C# identifier.");

        _config.EnsureExtensionsDirectory(workspacePath);
        var filePath = Path.Combine(_config.GetExtensionsPath(workspacePath), $"{name}.cs");

        if (File.Exists(filePath))
            throw new McpException($"File already exists: {filePath}. Use update_extension to modify it, or choose a different name.");

        var desc = description ?? $"Custom transform node: {name}";
        var content = GenerateTransformTemplate(name, inputType, outputType, code, desc);

        File.WriteAllText(filePath, content);
        return $"Created transform node '{name}' at: {filePath}\nInput: {inputType} -> Output: {outputType}\n\nUse reload_extensions to make it available in Bonsai.";
    }

    [McpServerTool, Description("Read the contents of an existing extension .cs file from the Extensions folder.")]
    public string read_extension(
        [Description("Name of the extension (without .cs extension)")] string name,
        [Description("Workflow folder containing the Extensions directory and Extensions.csproj. Defaults to the configured workspace.")] string? workspacePath = null)
    {
        var filePath = Path.Combine(_config.GetExtensionsPath(workspacePath), $"{name}.cs");

        if (!File.Exists(filePath))
            throw new McpException($"Extension file not found: {filePath}");

        var content = File.ReadAllText(filePath);
        return $"File: {filePath}\n---\n{content}";
    }

    [McpServerTool, Description("Update an existing extension .cs file with new content. Overwrites the entire file.")]
    public string update_extension(
        [Description("Name of the extension (without .cs extension)")] string name,
        [Description("Complete new C# source code for the file")] string newCode,
        [Description("Workflow folder containing the Extensions directory and Extensions.csproj. Defaults to the configured workspace.")] string? workspacePath = null)
    {
        var filePath = Path.Combine(_config.GetExtensionsPath(workspacePath), $"{name}.cs");

        if (!File.Exists(filePath))
            throw new McpException($"Extension file not found: {filePath}. Use create_source_node or create_transform_node to create new extensions.");

        File.WriteAllText(filePath, newCode);
        return $"Updated extension: {filePath}\n\nUse reload_extensions to apply changes in Bonsai.";
    }

    [McpServerTool, Description("List all custom C# extension files in the workflow folder's Extensions directory. Set workspacePath to the folder containing the workflow and Extensions.csproj; it defaults to the configured workspace.")]
    public string list_custom_nodes(
        [Description("Workflow folder containing the Extensions directory and Extensions.csproj. Defaults to the configured workspace.")] string? workspacePath = null)
    {
        var extPath = _config.GetExtensionsPath(workspacePath);

        if (!Directory.Exists(extPath))
            throw new McpException($"Extensions directory not found: {extPath}");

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
            + $"[Description({EscapeString(description)})]\n"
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
            + $"[Description({EscapeString(description)})]\n"
            + $"public class {name} : Transform<{inputType}, {outputType}>\n"
            + "{\n"
            + $"    public override IObservable<{outputType}> Process(IObservable<{inputType}> source)\n"
            + "    {\n"
            + $"        {code}\n"
            + "    }\n"
            + "}\n";
    }

    private static string EscapeString(string s) => JsonSerializer.Serialize(s);

    private static bool IsValidIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        if (!char.IsLetter(name[0]) && name[0] != '_')
            return false;
        return !CSharpKeywords.Contains(name) && name.All(c => char.IsLetterOrDigit(c) || c == '_');
    }
}
