using System.Text.Json.Serialization;
using Notification.Service.Hubs;
using Notification.Service.Services;
using Notification.Service.Workers;
using Shared.Contracts.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<NotificationStore>();
builder.Services.AddSingleton<TicketEventsConsumer>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TicketEventsConsumer>());

var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "http://localhost:5085")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

app.UseCors();

app.MapGet("/", () => Results.Ok(new
{
    service = "Notification.Service",
    status = "running",
    hub = "/hubs/support",
    recent = "/notifications/recent",
    health = "/health"
}));

app.MapGet("/health", (TicketEventsConsumer consumer) =>
{
    var mqConnected = consumer.IsConnected;
    var statusCode = mqConnected ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;

    return Results.Json(new
    {
        service = "Notification.Service",
        status = mqConnected ? "Healthy" : "Unhealthy",
        checks = new
        {
            rabbitmq = mqConnected ? "Healthy" : "Unhealthy",
            signalr = "Healthy"
        },
        timestamp = DateTimeOffset.UtcNow
    }, statusCode: statusCode);
});

app.MapGet("/notifications/recent", (string? userId, int limit = 50, NotificationStore store = default!) =>
    Results.Ok(store.GetRecent(userId, limit)));

app.MapHub<SupportHub>("/hubs/support");

app.Run();
