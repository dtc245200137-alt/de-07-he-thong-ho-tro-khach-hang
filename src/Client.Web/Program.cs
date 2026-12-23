var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/config.json", (IConfiguration config) => Results.Ok(new
{
    apiBaseUrl = config["ClientConfig:ApiBaseUrl"] ?? "http://localhost:5080",
    signalRHubUrl = config["ClientConfig:SignalRHubUrl"] ?? "http://localhost:5081/hubs/support",
    notificationApiUrl = config["ClientConfig:NotificationApiUrl"] ?? "http://localhost:5081"
}));

app.MapGet("/health", () => Results.Ok(new
{
    service = "Client.Web",
    status = "Healthy",
    timestamp = DateTimeOffset.UtcNow
}));

app.MapFallbackToFile("index.html");

app.Run();
