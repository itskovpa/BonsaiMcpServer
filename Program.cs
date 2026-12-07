using BonsaiMcpServer.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

// Parse custom args before passing to host builder
string? argExe = null, argWorkspace = null;
var hostArgs = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--bonsai-exe" && i + 1 < args.Length)
        argExe = args[++i];
    else if (args[i] == "--workspace" && i + 1 < args.Length)
        argWorkspace = args[++i];
    else
        hostArgs.Add(args[i]);
}

var builder = Host.CreateApplicationBuilder(hostArgs.ToArray());

builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

// Register core services
builder.Services.AddSingleton(BonsaiConfig.Load(argExe, argWorkspace));
builder.Services.AddSingleton<ErrorCollector>();
builder.Services.AddSingleton<BonsaiProcess>();
builder.Services.AddSingleton<BonsaiPackageBackend>();
builder.Services.AddSingleton<WorkflowParser>();

// Calls share a workflow directory and one Bonsai process. Finish each
// read/modify/write operation before another call sees the same state.
using var toolGate = new SemaphoreSlim(1, 1);
builder.Services.AddMcpServer(options =>
{
    options.ServerInfo = new()
    {
        Name = "bonsai-mcp",
        Version = typeof(Program).Assembly.GetName().Version!.ToString(3)
    };
})
.WithStdioServerTransport()
.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (request, cancellation) =>
{
    await toolGate.WaitAsync(cancellation);
    try { return await next(request, cancellation); }
    finally { toolGate.Release(); }
}))
.WithToolsFromAssembly();

await builder.Build().RunAsync();
