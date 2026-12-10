using BookCatalog.McpServer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

const string defaultGateway = "http://bookcatalog-alb-1196534455.eu-north-1.elb.amazonaws.com/";
var configuredGateway = Environment.GetEnvironmentVariable("BOOKCATALOG_GATEWAY_URL") ?? defaultGateway;
if (!Uri.TryCreate(configuredGateway, UriKind.Absolute, out var gateway) ||
    gateway.Scheme is not ("http" or "https"))
{
    Console.Error.WriteLine("BOOKCATALOG_GATEWAY_URL must be an absolute http(s) URL.");
    return 1;
}

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddSingleton(new BookCatalogClient(
    gateway, Environment.GetEnvironmentVariable("BOOKCATALOG_ADMIN_TOKEN")));
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
return 0;
