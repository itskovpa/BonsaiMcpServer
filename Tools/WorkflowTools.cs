using System.ComponentModel;
using System.Text.Json;
using BonsaiMcpServer.Core;
using ModelContextProtocol.Server;

namespace BonsaiMcpServer.Tools;

[McpServerToolType]
public class WorkflowTools
{
    private readonly BonsaiConfig _config;
    private readonly WorkflowParser _parser;

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public WorkflowTools(BonsaiConfig config, WorkflowParser parser)
    {
        _config = config;
        _parser = parser;
    }

    [McpServerTool, Description("Parse a .bonsai workflow file and return its complete graph structure as JSON, including all nodes (with index, type, name, properties) and edges (with from/to/label). Use depth to control nested workflow expansion.")]
    public string read_workflow(
        [Description("Path to the .bonsai workflow file (absolute or relative to workspace)")] string path,
        [Description("How deep to recurse into nested workflows (0=top-level only, -1=unlimited). Default: 1")] int depth = 1)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            var workflow = _parser.ParseWorkflow(doc, depth);
            return JsonSerializer.Serialize(workflow, JsonOpts);
        }
        catch (Exception ex)
        {
            return $"Error reading workflow: {ex.Message}";
        }
    }

    [McpServerTool, Description("Get detailed information about a specific node in a .bonsai workflow, including all properties and nested workflow contents. Use dotted indices to access nested workflow nodes (e.g. '0.3' means node 3 inside node 0's nested workflow).")]
    public string get_node(
        [Description("Path to the .bonsai workflow file")] string path,
        [Description("Node index (0-based) or dotted path for nested nodes (e.g. '0.3.2')")] string nodeIndex)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            var element = _parser.GetNodeElement(doc, nodeIndex);
            // Parse with full depth to see nested workflow content
            var info = _parser.ParseWorkflow(
                new System.Xml.Linq.XDocument(element), depth: -1);
            // Actually, we need to re-parse just this node. Let's use a simpler approach:
            var idx = int.Parse(nodeIndex.Split('.').Last());
            // Re-load and get the detailed parse
            var fullDoc = _parser.LoadWorkflow(fullPath);
            var workflow = _parser.ParseWorkflow(fullDoc, depth: -1);

            // Navigate to the right node through the nested structure
            var targetNode = NavigateToNode(workflow, nodeIndex);
            if (targetNode == null)
                return $"Could not find node at path: {nodeIndex}";

            return JsonSerializer.Serialize(targetNode, JsonOpts);
        }
        catch (ArgumentException ex)
        {
            return $"Error: {ex.Message}";
        }
        catch (Exception ex)
        {
            return $"Error: {ex.Message}";
        }
    }

    [McpServerTool, Description("Update a property value on a node in a .bonsai workflow. Works with Combinator-wrapped nodes, MemberSelector, and direct expression types.")]
    public string set_node_property(
        [Description("Path to the .bonsai workflow file")] string path,
        [Description("Node index (0-based) or dotted path for nested nodes")] string nodeIndex,
        [Description("Property name (e.g. 'Index', 'DueTime', 'PortName', 'Selector')")] string propertyName,
        [Description("New value for the property")] string value)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            _parser.SetNodeProperty(doc, nodeIndex, propertyName, value);
            _parser.SaveWorkflow(doc, fullPath);
            return $"Updated property '{propertyName}' to '{value}' on node {nodeIndex}.";
        }
        catch (ArgumentException ex)
        {
            return $"Error: {ex.Message}";
        }
    }

    [McpServerTool, Description("Add a new node to a .bonsai workflow. For Combinator-wrapped nodes use format 'Combinator:prefix:ClassName' (e.g. 'Combinator:rx:Timer'). For workflow containers use 'GroupWorkflow', 'NestedWorkflow', etc. For structural types use 'MemberSelector', 'ExternalizedMapping', etc.")]
    public string add_node(
        [Description("Path to the .bonsai workflow file")] string path,
        [Description("Node type. Examples: 'Combinator:rx:Timer', 'Combinator:BooleanProperty', 'GroupWorkflow', 'MemberSelector', 'WorkflowOutput'")] string nodeType,
        [Description("JSON object of property name-value pairs (e.g. '{\"DueTime\":\"PT1S\"}'). Optional.")] string? properties = null,
        [Description("Position to insert at (0-based). If omitted, appends to end.")] int? insertIndex = null)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        Dictionary<string, string>? propDict = null;
        if (!string.IsNullOrEmpty(properties))
        {
            try
            {
                propDict = JsonSerializer.Deserialize<Dictionary<string, string>>(properties);
            }
            catch (JsonException ex)
            {
                return $"Invalid properties JSON: {ex.Message}";
            }
        }

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            var actualIndex = _parser.AddNode(doc, nodeType, propDict, insertIndex);
            _parser.SaveWorkflow(doc, fullPath);
            return $"Added node of type '{nodeType}' at index {actualIndex}.";
        }
        catch (Exception ex)
        {
            return $"Error adding node: {ex.Message}";
        }
    }

    [McpServerTool, Description("Remove a node from a .bonsai workflow. All edges connected to the node are removed, and remaining edge indices are recalculated automatically.")]
    public string remove_node(
        [Description("Path to the .bonsai workflow file")] string path,
        [Description("Index of the node to remove (0-based)")] int nodeIndex)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            _parser.RemoveNode(doc, nodeIndex);
            _parser.SaveWorkflow(doc, fullPath);
            return $"Removed node at index {nodeIndex}. Edge indices have been recalculated.";
        }
        catch (ArgumentException ex)
        {
            return $"Error: {ex.Message}";
        }
    }

    [McpServerTool, Description("Add an edge (connection) between two nodes in a .bonsai workflow. Label is auto-assigned as 'Source1', 'Source2', etc. if not specified.")]
    public string add_edge(
        [Description("Path to the .bonsai workflow file")] string path,
        [Description("Source node index (0-based)")] int from,
        [Description("Target node index (0-based)")] int to,
        [Description("Edge label (e.g. 'Source1', 'Source2'). Auto-assigned if omitted.")] string? label = null)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            _parser.AddEdge(doc, from, to, label);
            _parser.SaveWorkflow(doc, fullPath);
            var assignedLabel = label ?? "(auto-assigned)";
            return $"Added edge from node {from} to node {to} with label '{assignedLabel}'.";
        }
        catch (ArgumentException ex)
        {
            return $"Error: {ex.Message}";
        }
    }

    [McpServerTool, Description("Remove an edge (connection) between two nodes in a .bonsai workflow.")]
    public string remove_edge(
        [Description("Path to the .bonsai workflow file")] string path,
        [Description("Source node index (0-based)")] int from,
        [Description("Target node index (0-based)")] int to)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            var removed = _parser.RemoveEdge(doc, from, to);
            if (removed)
            {
                _parser.SaveWorkflow(doc, fullPath);
                return $"Removed edge from node {from} to node {to}.";
            }
            return $"No edge found from node {from} to node {to}.";
        }
        catch (Exception ex)
        {
            return $"Error: {ex.Message}";
        }
    }

    [McpServerTool, Description("List all .bonsai workflow files in a directory (recursive search).")]
    public string list_workflows(
        [Description("Directory to search for .bonsai files. Defaults to configured workspace.")] string? searchPath = null)
    {
        var basePath = searchPath ?? _config.WorkspacePath;
        if (!Path.IsPathRooted(basePath))
            basePath = Path.GetFullPath(Path.Combine(_config.WorkspacePath, basePath));

        if (!Directory.Exists(basePath))
            return $"Directory not found: {basePath}";

        var files = Directory.GetFiles(basePath, "*.bonsai", SearchOption.AllDirectories);

        if (files.Length == 0)
            return $"No .bonsai files found in: {basePath}";

        var lines = new List<string> { $"Workflows in: {basePath}", "" };
        foreach (var file in files.OrderBy(f => f))
        {
            var info = new FileInfo(file);
            var relativePath = Path.GetRelativePath(basePath, file);
            lines.Add($"  {relativePath} ({info.Length} bytes, modified {info.LastWriteTime:yyyy-MM-dd HH:mm})");
        }

        return string.Join("\n", lines);
    }

    [McpServerTool, Description("Read the C# expression code from an ExpressionTransform or script node in a .bonsai workflow.")]
    public string read_expression_code(
        [Description("Path to the .bonsai workflow file")] string path,
        [Description("Node index (0-based) or dotted path for nested nodes")] string nodeIndex)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            var code = _parser.ReadExpressionCode(doc, nodeIndex);

            if (code == null)
                return $"Node at index {nodeIndex} is not a script/expression node or has no expression code.";

            return $"Expression code at node {nodeIndex}:\n---\n{code}";
        }
        catch (ArgumentException ex)
        {
            return $"Error: {ex.Message}";
        }
    }

    [McpServerTool, Description("Set or update the C# expression code in an ExpressionTransform or script node in a .bonsai workflow.")]
    public string set_expression_code(
        [Description("Path to the .bonsai workflow file")] string path,
        [Description("Node index (0-based) or dotted path for nested nodes")] string nodeIndex,
        [Description("The C# expression code to set")] string code)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
            return $"Workflow file not found: {fullPath}";

        try
        {
            var doc = _parser.LoadWorkflow(fullPath);
            _parser.SetExpressionCode(doc, nodeIndex, code);
            _parser.SaveWorkflow(doc, fullPath);
            return $"Updated expression code on node {nodeIndex}.";
        }
        catch (ArgumentException ex)
        {
            return $"Error: {ex.Message}";
        }
    }

    #region Helpers

    private string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path))
            return Path.GetFullPath(path);
        return Path.GetFullPath(Path.Combine(_config.WorkspacePath, path));
    }

    private static BonsaiNodeInfo? NavigateToNode(WorkflowInfo workflow, string nodeIndexPath)
    {
        var indices = nodeIndexPath.Split('.').Select(int.Parse).ToArray();
        var current = workflow;

        for (int i = 0; i < indices.Length; i++)
        {
            if (indices[i] < 0 || indices[i] >= current.Nodes.Count)
                return null;

            var node = current.Nodes[indices[i]];

            if (i == indices.Length - 1)
                return node;

            if (node.NestedWorkflow == null)
                return null;

            current = node.NestedWorkflow;
        }

        return null;
    }

    #endregion
}
