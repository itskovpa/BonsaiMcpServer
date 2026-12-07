using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace BonsaiMcpServer.Core;

#region Data Models

public class WorkflowInfo
{
    [JsonPropertyName("nodes")]
    public List<BonsaiNodeInfo> Nodes { get; set; } = new();

    [JsonPropertyName("edges")]
    public List<BonsaiEdgeInfo> Edges { get; set; } = new();
}

public class BonsaiNodeInfo
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("expressionType")]
    public string ExpressionType { get; set; } = "";

    [JsonPropertyName("combinatorType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CombinatorType { get; set; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("description")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    [JsonPropertyName("isDisabled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsDisabled { get; set; }

    [JsonPropertyName("innerExpressionType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InnerExpressionType { get; set; }

    [JsonPropertyName("innerCombinatorType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InnerCombinatorType { get; set; }

    [JsonPropertyName("properties")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Properties { get; set; }

    [JsonPropertyName("hasNestedWorkflow")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasNestedWorkflow { get; set; }

    [JsonPropertyName("nestedWorkflow")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorkflowInfo? NestedWorkflow { get; set; }

    [JsonPropertyName("expressionCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExpressionCode { get; set; }
}

public class BonsaiEdgeInfo
{
    [JsonPropertyName("from")]
    public int From { get; set; }

    [JsonPropertyName("to")]
    public int To { get; set; }

    [JsonPropertyName("label")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; set; }
}

#endregion

public class WorkflowParser
{
    private static readonly XNamespace BonsaiNs = "https://bonsai-rx.org/2018/workflow";
    private static readonly XNamespace XsiNs = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly HashSet<string> WorkflowContainerTypes = new()
    {
        "GroupWorkflow", "NestedWorkflow", "SelectMany", "Condition",
        "CreateObservable", "WindowWorkflow", "Defer"
    };

    private static readonly HashSet<string> StructuralChildNames = new()
    {
        "Name", "Description", "Workflow", "Property", "PropertyMappings",
        "Combinator", "Builder", "Expression"
    };

    /// <summary>
    /// Well-known Bonsai namespace prefixes and their CLR namespace strings.
    /// Used by create_workflow to resolve shorthand like "rx" → full CLR namespace.
    /// </summary>
    public static readonly Dictionary<string, string> KnownNamespaces = new()
    {
        ["rx"] = "clr-namespace:Bonsai.Reactive;assembly=Bonsai.Core",
        ["io"] = "clr-namespace:Bonsai.IO;assembly=Bonsai.System",
        ["dsp"] = "clr-namespace:Bonsai.Dsp;assembly=Bonsai.Dsp",
        ["scr"] = "clr-namespace:Bonsai.Scripting.Expressions;assembly=Bonsai.Scripting.Expressions",
        ["vid"] = "clr-namespace:Bonsai.Video;assembly=Bonsai.Video",
        ["vis"] = "clr-namespace:Bonsai.Vision;assembly=Bonsai.Vision",
        ["ard"] = "clr-namespace:Bonsai.Arduino;assembly=Bonsai.Arduino",
        ["harp"] = "clr-namespace:Bonsai.Harp;assembly=Bonsai.Harp",
        ["num"] = "clr-namespace:Bonsai.Numerics;assembly=Bonsai.Numerics",
        ["win"] = "clr-namespace:Bonsai.Windows.Input;assembly=Bonsai.Windows.Input",
        ["osc"] = "clr-namespace:Bonsai.Osc;assembly=Bonsai.Osc",
        ["audio"] = "clr-namespace:Bonsai.Audio;assembly=Bonsai.Audio",
    };

    public record PipelineNodeSpec(string NodeType, Dictionary<string, string>? Properties = null);

    #region File I/O

    public XDocument LoadWorkflow(string path)
    {
        return XDocument.Load(path, LoadOptions.PreserveWhitespace);
    }

    public void SaveWorkflow(XDocument doc, string path)
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            OmitXmlDeclaration = false,
            Encoding = new System.Text.UTF8Encoding(true) // UTF-8 with BOM (Bonsai default)
        };

        // Write alongside the destination so the final rename stays on the
        // same filesystem. A failed serialization must not truncate a workflow.
        var destination = Path.GetFullPath(path);
        var tempPath = Path.Combine(Path.GetDirectoryName(destination)!,
            $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
        var tempCreated = false;
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                tempCreated = true;
                using var writer = XmlWriter.Create(stream, settings);
                doc.Save(writer);
            }

            File.Move(tempPath, destination, overwrite: true);
            tempCreated = false;
        }
        finally
        {
            if (tempCreated && File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    /// <summary>
    /// Create a new empty .bonsai workflow XDocument with the required XML structure.
    /// </summary>
    public XDocument CreateEmptyWorkflow(string version = "2.9.3",
        Dictionary<string, string>? namespaces = null)
    {
        var root = new XElement(BonsaiNs + "WorkflowBuilder",
            new XAttribute("Version", version),
            new XAttribute(XNamespace.Xmlns + "xsi", XsiNs.NamespaceName));

        // Add custom namespace declarations
        if (namespaces != null)
        {
            foreach (var (prefix, clrNs) in namespaces)
            {
                root.Add(new XAttribute(XNamespace.Xmlns + prefix, clrNs));
            }
        }

        root.Add(new XElement(BonsaiNs + "Workflow",
            new XElement(BonsaiNs + "Nodes"),
            new XElement(BonsaiNs + "Edges")));

        return new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            root);
    }

    /// <summary>
    /// Add a linear pipeline of nodes to a workflow, auto-wiring each node to the next.
    /// </summary>
    public List<int> CreatePipeline(XDocument doc, List<PipelineNodeSpec> nodes)
    {
        var indices = new List<int>();

        for (int i = 0; i < nodes.Count; i++)
        {
            var spec = nodes[i];
            var idx = AddNode(doc, spec.NodeType, spec.Properties);
            indices.Add(idx);

            if (i > 0)
            {
                AddEdge(doc, indices[i - 1], indices[i]);
            }
        }

        return indices;
    }

    #endregion

    #region Reading

    public WorkflowInfo ParseWorkflow(XDocument doc, int depth = 1)
    {
        var workflowEl = doc.Root?.Element(BonsaiNs + "Workflow");
        if (workflowEl == null)
            throw new ArgumentException("No <Workflow> element found in document root.");

        return ParseWorkflowElement(workflowEl, depth);
    }

    private WorkflowInfo ParseWorkflowElement(XElement workflowEl, int depth)
    {
        var result = new WorkflowInfo();

        var nodesEl = workflowEl.Element(BonsaiNs + "Nodes");
        if (nodesEl != null)
        {
            var expressions = nodesEl.Elements(BonsaiNs + "Expression").ToList();
            for (int i = 0; i < expressions.Count; i++)
            {
                result.Nodes.Add(ParseNode(expressions[i], i, depth));
            }
        }

        var edgesEl = workflowEl.Element(BonsaiNs + "Edges");
        if (edgesEl != null)
        {
            foreach (var edgeEl in edgesEl.Elements(BonsaiNs + "Edge"))
            {
                result.Edges.Add(new BonsaiEdgeInfo
                {
                    From = int.Parse(edgeEl.Attribute("From")?.Value ?? "0"),
                    To = int.Parse(edgeEl.Attribute("To")?.Value ?? "0"),
                    Label = edgeEl.Attribute("Label")?.Value
                });
            }
        }

        return result;
    }

    private BonsaiNodeInfo ParseNode(XElement expr, int index, int depth)
    {
        var node = new BonsaiNodeInfo { Index = index };
        var xsiType = GetXsiType(expr);
        node.ExpressionType = xsiType ?? "Unknown";

        // Handle Disable wrapper
        if (xsiType == "Disable")
        {
            node.IsDisabled = true;
            var builderEl = expr.Element(BonsaiNs + "Builder");
            if (builderEl != null)
            {
                var innerType = GetXsiType(builderEl);
                node.InnerExpressionType = innerType;
                ParseNodeContent(node, builderEl, innerType, depth);
            }
            return node;
        }

        ParseNodeContent(node, expr, xsiType, depth);
        return node;
    }

    private void ParseNodeContent(BonsaiNodeInfo node, XElement el, string? xsiType, int depth)
    {
        // Read Name and Description (in default Bonsai namespace)
        node.Name = el.Element(BonsaiNs + "Name")?.Value;
        node.Description = el.Element(BonsaiNs + "Description")?.Value;

        if (xsiType == "Combinator")
        {
            var combEl = el.Element(BonsaiNs + "Combinator");
            if (combEl != null)
            {
                node.CombinatorType = GetXsiType(combEl);
                var props = ExtractProperties(combEl);
                if (props.Count > 0)
                    node.Properties = props;
            }
        }
        else if (xsiType != null && IsExpressionTransform(xsiType, el))
        {
            // Script node — find the Expression element containing code
            node.ExpressionCode = FindExpressionCode(el);
            var props = ExtractProperties(el);
            if (props.Count > 0)
                node.Properties = props;
        }
        else if (xsiType == "MemberSelector")
        {
            var selector = el.Element(BonsaiNs + "Selector")?.Value;
            if (selector != null)
                node.Properties = new Dictionary<string, string> { ["Selector"] = selector };
        }
        else if (xsiType == "ExternalizedMapping")
        {
            var propEls = el.Elements(BonsaiNs + "Property").ToList();
            if (propEls.Count > 0)
            {
                node.Properties = new Dictionary<string, string>();
                foreach (var p in propEls)
                {
                    var name = p.Attribute("Name")?.Value ?? "";
                    var displayName = p.Attribute("DisplayName")?.Value;
                    node.Properties[name] = displayName ?? name;
                }
            }
        }
        else if (xsiType == "SubscribeSubject" || xsiType == "AsyncSubject" ||
                 xsiType == "ReplaySubject" || xsiType == "BehaviorSubject" ||
                 xsiType == "PublishSubject" || xsiType == "ResourceSubject")
        {
            // Subject types — Name is already captured above
        }
        else if (xsiType != null && !WorkflowContainerTypes.Contains(xsiType) &&
                 xsiType != "WorkflowInput" && xsiType != "WorkflowOutput")
        {
            // Direct expression type with properties
            var props = ExtractProperties(el);
            if (props.Count > 0)
                node.Properties = props;
        }

        // Nested workflow
        var nestedWf = el.Element(BonsaiNs + "Workflow");
        if (nestedWf != null)
        {
            node.HasNestedWorkflow = true;
            if (depth != 0)
            {
                node.NestedWorkflow = ParseWorkflowElement(nestedWf, depth > 0 ? depth - 1 : depth);
            }
        }
    }

    private Dictionary<string, string> ExtractProperties(XElement container)
    {
        var props = new Dictionary<string, string>();

        foreach (var child in container.Elements())
        {
            var localName = child.Name.LocalName;

            // Skip structural elements in Bonsai namespace
            if (child.Name.Namespace == BonsaiNs && StructuralChildNames.Contains(localName))
                continue;

            // For simple leaf elements, capture name -> text value
            if (!child.HasElements)
            {
                props[localName] = child.Value;
            }
            else
            {
                // Complex elements — serialize to condensed XML
                props[localName] = child.ToString(SaveOptions.DisableFormatting);
            }
        }

        return props;
    }

    /// <summary>
    /// Navigate to a node element using a dotted index path (e.g., "0.3.2").
    /// Each segment navigates into the nested workflow of the current node.
    /// </summary>
    public XElement GetNodeElement(XDocument doc, string nodeIndexPath)
    {
        var indices = nodeIndexPath.Split('.').Select(int.Parse).ToArray();

        var workflowEl = doc.Root!.Element(BonsaiNs + "Workflow")!;

        for (int i = 0; i < indices.Length; i++)
        {
            var nodesEl = workflowEl.Element(BonsaiNs + "Nodes")
                ?? throw new ArgumentException($"No <Nodes> element found at depth {i}.");

            var expressions = nodesEl.Elements(BonsaiNs + "Expression").ToList();

            if (indices[i] < 0 || indices[i] >= expressions.Count)
                throw new ArgumentException(
                    $"Node index {indices[i]} out of range (workflow has {expressions.Count} nodes) at depth {i}.");

            var expression = expressions[indices[i]];

            if (i < indices.Length - 1)
            {
                // Need to descend into nested workflow
                var target = expression;
                var exprType = GetXsiType(expression);

                // Handle Disable wrapper
                if (exprType == "Disable")
                {
                    target = expression.Element(BonsaiNs + "Builder") ?? expression;
                }

                workflowEl = target.Element(BonsaiNs + "Workflow")
                    ?? throw new ArgumentException(
                        $"Node at index {indices[i]} (depth {i}) does not contain a nested workflow.");
            }
            else
            {
                return expression;
            }
        }

        throw new ArgumentException("Empty node index path.");
    }

    /// <summary>
    /// Get the <Workflow> element containing the node at the given path.
    /// For a simple index like "5", returns the top-level Workflow.
    /// For "0.3.5", returns node 0 → node 3's nested Workflow.
    /// </summary>
    private XElement GetContainingWorkflow(XDocument doc, string nodeIndexPath)
    {
        var indices = nodeIndexPath.Split('.').Select(int.Parse).ToArray();

        var workflowEl = doc.Root!.Element(BonsaiNs + "Workflow")!;

        // Navigate to the parent workflow (all indices except the last)
        for (int i = 0; i < indices.Length - 1; i++)
        {
            var nodesEl = workflowEl.Element(BonsaiNs + "Nodes")!;
            var expressions = nodesEl.Elements(BonsaiNs + "Expression").ToList();
            var expression = expressions[indices[i]];

            var target = expression;
            if (GetXsiType(expression) == "Disable")
                target = expression.Element(BonsaiNs + "Builder") ?? expression;

            workflowEl = target.Element(BonsaiNs + "Workflow")
                ?? throw new ArgumentException($"Node at index {indices[i]} has no nested workflow.");
        }

        return workflowEl;
    }

    public string? ReadExpressionCode(XDocument doc, string nodeIndexPath)
    {
        var element = GetNodeElement(doc, nodeIndexPath);
        var target = element;

        if (GetXsiType(element) == "Disable")
            target = element.Element(BonsaiNs + "Builder") ?? element;

        return FindExpressionCode(target);
    }

    #endregion

    #region Mutation: Properties

    public void SetNodeProperty(XDocument doc, string nodeIndexPath, string propertyName, string value)
    {
        var element = GetNodeElement(doc, nodeIndexPath);
        var target = element;

        if (GetXsiType(element) == "Disable")
            target = element.Element(BonsaiNs + "Builder") ?? element;

        var xsiType = GetXsiType(target);

        if (xsiType == "Combinator")
        {
            var combEl = target.Element(BonsaiNs + "Combinator")
                ?? throw new ArgumentException("Combinator node has no inner <Combinator> element.");
            SetPropertyOnElement(combEl, propertyName, value);
        }
        else if (xsiType == "MemberSelector" && propertyName == "Selector")
        {
            var selectorEl = target.Element(BonsaiNs + "Selector");
            if (selectorEl != null)
                selectorEl.Value = value;
            else
                target.Add(new XElement(BonsaiNs + "Selector", value));
        }
        else
        {
            SetPropertyOnElement(target, propertyName, value);
        }
    }

    private void SetPropertyOnElement(XElement container, string propertyName, string value)
    {
        // Find existing property element (any namespace) with matching local name
        var existing = container.Elements()
            .FirstOrDefault(e => e.Name.LocalName == propertyName);

        if (existing != null)
        {
            // Check if value contains XML
            if (value.TrimStart().StartsWith("<"))
            {
                try
                {
                    var fragment = XElement.Parse(value);
                    existing.ReplaceWith(fragment);
                    return;
                }
                catch { /* treat as plain text */ }
            }
            existing.Value = value;
        }
        else
        {
            // Need to determine the correct namespace for new property
            // Look at existing children to infer the namespace
            var existingChild = container.Elements()
                .FirstOrDefault(e => e.Name.Namespace != BonsaiNs);

            XNamespace propNs;
            if (existingChild != null)
            {
                propNs = existingChild.Name.Namespace;
            }
            else
            {
                // Try to resolve from xsi:type prefix
                var typeStr = GetXsiType(container);
                if (typeStr != null && typeStr.Contains(':'))
                {
                    var prefix = typeStr.Split(':')[0];
                    propNs = container.GetNamespaceOfPrefix(prefix) ?? BonsaiNs;
                }
                else
                {
                    propNs = BonsaiNs;
                }
            }

            container.Add(new XElement(propNs + propertyName, value));
        }
    }

    #endregion

    #region Mutation: Nodes

    public int AddNode(XDocument doc, string nodeType, Dictionary<string, string>? properties = null,
        int? insertIndex = null, string? workflowPath = null)
    {
        var workflowEl = workflowPath != null
            ? GetContainingWorkflow(doc, workflowPath + ".0") // hack: append .0 so it navigates to the right workflow
            : doc.Root!.Element(BonsaiNs + "Workflow")!;

        var nodesEl = workflowEl.Element(BonsaiNs + "Nodes");
        if (nodesEl == null)
        {
            nodesEl = new XElement(BonsaiNs + "Nodes");
            workflowEl.AddFirst(nodesEl);
        }

        var expressions = nodesEl.Elements(BonsaiNs + "Expression").ToList();
        var newExpression = CreateExpressionElement(doc, nodeType, properties);

        int actualIndex;
        if (insertIndex.HasValue && insertIndex.Value >= 0 && insertIndex.Value < expressions.Count)
        {
            expressions[insertIndex.Value].AddBeforeSelf(newExpression);
            actualIndex = insertIndex.Value;
            AdjustEdgeIndicesForInsert(workflowEl, insertIndex.Value);
        }
        else
        {
            nodesEl.Add(newExpression);
            actualIndex = expressions.Count;
        }

        return actualIndex;
    }

    private XElement CreateExpressionElement(XDocument doc, string nodeType, Dictionary<string, string>? properties)
    {
        XElement newExpr;

        // These nested workflow builders are in Bonsai.Reactive, not the
        // default workflow namespace. Accept the documented short names too.
        if (nodeType is "SelectMany" or "Condition" or "Defer" or "CreateObservable")
            nodeType = "rx:" + nodeType;

        // xsi:type is a QName: XML does not create its namespace declaration
        // automatically because the type name is stored as an attribute value.
        var typeName = nodeType.StartsWith("Combinator:")
            ? nodeType.Substring("Combinator:".Length) : nodeType;
        if (typeName.Contains(':'))
        {
            var prefix = typeName.Split(':')[0];
            if (doc.Root?.GetNamespaceOfPrefix(prefix) == null)
            {
                if (!KnownNamespaces.TryGetValue(prefix, out var namespaceName))
                    throw new ArgumentException($"Namespace prefix '{prefix}' is not declared. Add it when creating the workflow.");
                doc.Root!.Add(new XAttribute(XNamespace.Xmlns + prefix, namespaceName));
            }
        }

        if (nodeType.StartsWith("Combinator:"))
        {
            var innerType = nodeType.Substring("Combinator:".Length);
            newExpr = new XElement(BonsaiNs + "Expression",
                new XAttribute(XsiNs + "type", "Combinator"),
                new XElement(BonsaiNs + "Combinator",
                    new XAttribute(XsiNs + "type", innerType)));

            if (properties != null)
            {
                var combEl = newExpr.Element(BonsaiNs + "Combinator")!;
                var propNs = ResolvePropertyNamespace(doc, innerType);
                foreach (var (key, value) in properties)
                {
                    combEl.Add(new XElement(propNs + key, value));
                }
            }
        }
        else if (WorkflowContainerTypes.Contains(nodeType) ||
                 nodeType is "rx:SelectMany" or "rx:Condition" or "rx:Defer" or "rx:CreateObservable")
        {
            newExpr = new XElement(BonsaiNs + "Expression",
                new XAttribute(XsiNs + "type", nodeType));

            if (properties != null && properties.TryGetValue("Name", out var name))
                newExpr.Add(new XElement(BonsaiNs + "Name", name));

            newExpr.Add(new XElement(BonsaiNs + "Workflow",
                new XElement(BonsaiNs + "Nodes"),
                new XElement(BonsaiNs + "Edges")));
        }
        else if (nodeType == "MemberSelector")
        {
            newExpr = new XElement(BonsaiNs + "Expression",
                new XAttribute(XsiNs + "type", "MemberSelector"));

            if (properties != null && properties.TryGetValue("Selector", out var sel))
                newExpr.Add(new XElement(BonsaiNs + "Selector", sel));
        }
        else if (nodeType == "ExternalizedMapping")
        {
            newExpr = new XElement(BonsaiNs + "Expression",
                new XAttribute(XsiNs + "type", "ExternalizedMapping"));

            if (properties != null)
            {
                foreach (var (key, value) in properties)
                {
                    var propEl = new XElement(BonsaiNs + "Property", new XAttribute("Name", key));
                    if (value != key)
                        propEl.Add(new XAttribute("DisplayName", value));
                    newExpr.Add(propEl);
                }
            }
        }
        else if (nodeType == "WorkflowInput")
        {
            newExpr = new XElement(BonsaiNs + "Expression",
                new XAttribute(XsiNs + "type", "WorkflowInput"));
            if (properties != null && properties.TryGetValue("Name", out var n))
                newExpr.Add(new XElement(BonsaiNs + "Name", n));
        }
        else if (nodeType == "WorkflowOutput")
        {
            newExpr = new XElement(BonsaiNs + "Expression",
                new XAttribute(XsiNs + "type", "WorkflowOutput"));
        }
        else if (nodeType.Contains(':'))
        {
            // Direct prefixed type (e.g., "scr:ExpressionTransform", "io:CsvReader")
            newExpr = new XElement(BonsaiNs + "Expression",
                new XAttribute(XsiNs + "type", nodeType));

            if (properties != null)
            {
                var propNs = ResolvePropertyNamespace(doc, nodeType);
                foreach (var (key, value) in properties)
                {
                    newExpr.Add(new XElement(propNs + key, value));
                }
            }
        }
        else
        {
            // Simple unprefixed type (e.g., "Equal", "GreaterThan", subject types)
            newExpr = new XElement(BonsaiNs + "Expression",
                new XAttribute(XsiNs + "type", nodeType));

            if (properties != null)
            {
                // Name goes in Bonsai namespace
                if (properties.TryGetValue("Name", out var name))
                    newExpr.Add(new XElement(BonsaiNs + "Name", name));

                foreach (var (key, value) in properties)
                {
                    if (key == "Name") continue;
                    newExpr.Add(new XElement(BonsaiNs + key, value));
                }
            }
        }

        return newExpr;
    }

    public void RemoveNode(XDocument doc, int nodeIndex, string? workflowPath = null)
    {
        var workflowEl = workflowPath != null
            ? GetContainingWorkflow(doc, workflowPath + ".0")
            : doc.Root!.Element(BonsaiNs + "Workflow")!;

        var nodesEl = workflowEl.Element(BonsaiNs + "Nodes")
            ?? throw new ArgumentException("No <Nodes> element found.");

        var expressions = nodesEl.Elements(BonsaiNs + "Expression").ToList();

        if (nodeIndex < 0 || nodeIndex >= expressions.Count)
            throw new ArgumentException(
                $"Node index {nodeIndex} out of range (workflow has {expressions.Count} nodes).");

        // Remove the node
        expressions[nodeIndex].Remove();

        // Fix edges
        var edgesEl = workflowEl.Element(BonsaiNs + "Edges");
        if (edgesEl != null)
        {
            var edges = edgesEl.Elements(BonsaiNs + "Edge").ToList();
            foreach (var edge in edges)
            {
                var from = int.Parse(edge.Attribute("From")!.Value);
                var to = int.Parse(edge.Attribute("To")!.Value);

                if (from == nodeIndex || to == nodeIndex)
                {
                    edge.Remove();
                    continue;
                }

                if (from > nodeIndex)
                    edge.SetAttributeValue("From", from - 1);
                if (to > nodeIndex)
                    edge.SetAttributeValue("To", to - 1);
            }
        }
    }

    #endregion

    #region Mutation: Edges

    public void AddEdge(XDocument doc, int from, int to, string? label = null, string? workflowPath = null)
    {
        var workflowEl = workflowPath != null
            ? GetContainingWorkflow(doc, workflowPath + ".0")
            : doc.Root!.Element(BonsaiNs + "Workflow")!;

        var nodesEl = workflowEl.Element(BonsaiNs + "Nodes");
        var nodeCount = nodesEl?.Elements(BonsaiNs + "Expression").Count() ?? 0;

        if (from < 0 || from >= nodeCount)
            throw new ArgumentException($"From index {from} out of range (workflow has {nodeCount} nodes).");
        if (to < 0 || to >= nodeCount)
            throw new ArgumentException($"To index {to} out of range (workflow has {nodeCount} nodes).");

        var edgesEl = workflowEl.Element(BonsaiNs + "Edges");
        if (edgesEl == null)
        {
            edgesEl = new XElement(BonsaiNs + "Edges");
            workflowEl.Add(edgesEl);
        }

        if (label == null)
        {
            var existingToTarget = edgesEl.Elements(BonsaiNs + "Edge")
                .Count(e => int.Parse(e.Attribute("To")!.Value) == to);
            label = $"Source{existingToTarget + 1}";
        }

        edgesEl.Add(new XElement(BonsaiNs + "Edge",
            new XAttribute("From", from),
            new XAttribute("To", to),
            new XAttribute("Label", label)));
    }

    public bool RemoveEdge(XDocument doc, int from, int to, string? workflowPath = null)
    {
        var workflowEl = workflowPath != null
            ? GetContainingWorkflow(doc, workflowPath + ".0")
            : doc.Root!.Element(BonsaiNs + "Workflow")!;

        var edgesEl = workflowEl.Element(BonsaiNs + "Edges");
        if (edgesEl == null) return false;

        var edge = edgesEl.Elements(BonsaiNs + "Edge")
            .FirstOrDefault(e =>
                int.Parse(e.Attribute("From")!.Value) == from &&
                int.Parse(e.Attribute("To")!.Value) == to);

        if (edge == null) return false;

        edge.Remove();
        return true;
    }

    #endregion

    #region Mutation: Expression Code

    public void SetExpressionCode(XDocument doc, string nodeIndexPath, string code)
    {
        var element = GetNodeElement(doc, nodeIndexPath);
        var target = element;

        if (GetXsiType(element) == "Disable")
            target = element.Element(BonsaiNs + "Builder") ?? element;

        // Find the Expression element containing code (any namespace with local name "Expression")
        var codeEl = target.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Expression" && e.Name.Namespace != BonsaiNs);

        if (codeEl != null)
        {
            codeEl.Value = code;
        }
        else
        {
            // Try to determine the correct namespace from xsi:type
            var xsiType = GetXsiType(target);
            if (xsiType != null && xsiType.Contains(':'))
            {
                var prefix = xsiType.Split(':')[0];
                var ns = target.GetNamespaceOfPrefix(prefix);
                if (ns != null)
                {
                    target.Add(new XElement(ns + "Expression", code));
                    return;
                }
            }
            throw new ArgumentException(
                $"Node at {nodeIndexPath} is not a script/expression node or has no expression element.");
        }
    }

    #endregion

    #region Helpers

    private static string? GetXsiType(XElement element)
    {
        return element.Attribute(XsiNs + "type")?.Value;
    }

    private bool IsExpressionTransform(string xsiType, XElement el)
    {
        // Check if it's a known expression transform type (prefixed, e.g. "scr:ExpressionTransform")
        if (xsiType.EndsWith("ExpressionTransform") || xsiType.EndsWith("PythonTransform"))
            return true;

        // Also check if the element has an "Expression" child in a non-default namespace
        return el.Elements().Any(e => e.Name.LocalName == "Expression" && e.Name.Namespace != BonsaiNs);
    }

    private string? FindExpressionCode(XElement el)
    {
        var codeEl = el.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Expression" && e.Name.Namespace != BonsaiNs);
        return codeEl?.Value;
    }

    private XNamespace ResolvePropertyNamespace(XDocument doc, string prefixedType)
    {
        if (!prefixedType.Contains(':'))
            return BonsaiNs;

        var prefix = prefixedType.Split(':')[0];
        var ns = doc.Root?.GetNamespaceOfPrefix(prefix);
        return ns ?? BonsaiNs;
    }

    private void AdjustEdgeIndicesForInsert(XElement workflowEl, int insertIndex)
    {
        var edgesEl = workflowEl.Element(BonsaiNs + "Edges");
        if (edgesEl == null) return;

        foreach (var edge in edgesEl.Elements(BonsaiNs + "Edge"))
        {
            var from = int.Parse(edge.Attribute("From")!.Value);
            var to = int.Parse(edge.Attribute("To")!.Value);

            if (from >= insertIndex)
                edge.SetAttributeValue("From", from + 1);
            if (to >= insertIndex)
                edge.SetAttributeValue("To", to + 1);
        }
    }

    #endregion
}
