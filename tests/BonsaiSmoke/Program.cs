using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

if (args.Length != 2 || !File.Exists(args[0]) || !File.Exists(args[1]))
    throw new ArgumentException("Pass the published server DLL and a restored Windows Bonsai.exe.");

var server = Path.GetFullPath(args[0]);
var bonsai = Path.GetFullPath(args[1]);
var workspace = Directory.CreateTempSubdirectory("bonsai-mcp-smoke-");
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
try
{
    var transport = new StdioClientTransport(new()
    {
        Command = "dotnet",
        Arguments = [server, "--bonsai-exe", bonsai, "--workspace", workspace.FullName]
    });
    await using var client = await McpClient.CreateAsync(transport, cancellationToken: deadline.Token);
    var tools = await client.ListToolsAsync(cancellationToken: deadline.Token);
    if (client.NegotiatedProtocolVersion != "2026-07-28" || tools.Count != 32)
        throw new InvalidOperationException($"Discovered protocol {client.NegotiatedProtocolVersion} and {tools.Count} tools.");

    async Task<string> Call(string name, Dictionary<string, object?>? arguments = null)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: deadline.Token);
        var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        if (result.IsError == true) throw new InvalidOperationException($"{name}: {text}");
        return text;
    }

    await Call("create_source_node", new()
    {
        ["name"] = "TestRange", ["outputType"] = "int",
        ["code"] = "return Observable.Range(1, 5);"
    });
    await Call("create_transform_node", new()
    {
        ["name"] = "TestScale", ["inputType"] = "int", ["outputType"] = "int",
        ["code"] = """return source.Select(x => 10 * x).Do(x => Console.WriteLine("sample=" + x));"""
    });

    const string workflow = "Synthetic range.bonsai";
    await Call("create_pipeline", new()
    {
        ["path"] = workflow,
        ["namespaces"] = """{"local":"clr-namespace:;assembly=Extensions"}""",
        ["nodes"] = """
            [{"type":"Combinator:local:TestRange"},
             {"type":"Combinator:rx:Take","properties":{"Count":"2"}},
             {"type":"Combinator:local:TestScale"}]
            """
    });
    var started = await Call("run_workflow", new() { ["path"] = workflow, ["noEditor"] = true });
    Console.WriteLine(started);
    var wait = System.Diagnostics.Stopwatch.StartNew();
    while ((await Call("get_status")).Contains("State: Running", StringComparison.Ordinal))
    {
        if (wait.Elapsed > TimeSpan.FromSeconds(45))
            throw new TimeoutException($"Bonsai is still running. {await Call("get_errors", new() { ["count"] = 100 })}");
        await Task.Delay(100, deadline.Token);
    }

    var logs = await Call("get_errors", new() { ["count"] = 100 });
    if (!logs.StartsWith('['))
        throw new InvalidOperationException($"{started}\n{logs}");
    using var entries = JsonDocument.Parse(logs);
    var messages = entries.RootElement.EnumerateArray().ToArray();
    var samples = messages.Where(e => e.GetProperty("source").GetString() == "stdout")
        .Select(e => e.GetProperty("message").GetString())
        .Where(message => message?.StartsWith("sample=", StringComparison.Ordinal) == true);
    if (messages.Any(e => e.GetProperty("level").GetString() == "Error") ||
        !samples.SequenceEqual(["sample=10", "sample=20"]))
        throw new InvalidOperationException($"{started}\n{logs}");

    Console.WriteLine($"MCP {client.NegotiatedProtocolVersion}, {tools.Count} tools. Bonsai emitted sample=10 and sample=20.");
}
finally
{
    workspace.Delete(recursive: true);
}
