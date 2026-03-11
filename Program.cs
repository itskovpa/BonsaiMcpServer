using BonsaiMcpServer.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

Console.Error.WriteLine("[bonsai-mcp] Starting server...");
Console.Error.Flush();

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

// Suppress logging (MCP uses stdio for protocol messages)
builder.Logging.ClearProviders();
builder.Logging.SetMinimumLevel(LogLevel.Warning);

// Register core services
var config = BonsaiConfig.Load();

// Command-line args override everything
if (!string.IsNullOrEmpty(argExe))
    config.BonsaiExePath = argExe;
if (!string.IsNullOrEmpty(argWorkspace))
    config.WorkspacePath = argWorkspace;

Console.Error.WriteLine($"[bonsai-mcp] Bonsai.exe: {config.BonsaiExePath}");
Console.Error.WriteLine($"[bonsai-mcp] Workspace: {config.WorkspacePath}");
Console.Error.Flush();

var errors = new ErrorCollector();
var bonsaiProcess = new BonsaiProcess(config, errors);

var workflowParser = new WorkflowParser();

builder.Services.AddSingleton(config);
builder.Services.AddSingleton(errors);
builder.Services.AddSingleton(bonsaiProcess);
builder.Services.AddSingleton(workflowParser);

// Register MCP server with stdio transport and auto-discover tools
builder.Services.AddMcpServer(options =>
{
    options.ServerInfo = new()
    {
        Name = "bonsai-mcp",
        Version = "1.0.0"
    };
})
.WithStdioServerTransport()
.WithToolsFromAssembly();

Console.Error.WriteLine("[bonsai-mcp] Server configured, starting host...");
Console.Error.Flush();

var app = builder.Build();

// Cleanup on shutdown
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
lifetime.ApplicationStopping.Register(() =>
{
    Console.Error.WriteLine("[bonsai-mcp] Shutting down...");
    bonsaiProcess.Dispose();
});

await app.RunAsync();
