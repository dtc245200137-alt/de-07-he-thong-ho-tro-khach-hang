using Assignment.Worker.Workers;
using Shared.Contracts.Messaging;
using Support.Infrastructure;
using Support.Infrastructure.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSupportDatabase(builder.Configuration);
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<TicketAssignmentWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TicketAssignmentWorker>());

var app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    service = "Assignment.Worker",
    status = "running",
    health = "/health"
}));

app.MapGet("/health", async (SupportDbContext db, TicketAssignmentWorker worker, CancellationToken ct) =>
{
    var dbHealthy = false;
    try
    {
        dbHealthy = await db.Database.CanConnectAsync(ct);
    }
    catch
    {
        dbHealthy = false;
    }

    var mqConnected = worker.IsConnected;
    var statusCode = dbHealthy && mqConnected ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;

    return Results.Json(new
    {
        service = "Assignment.Worker",
        status = dbHealthy && mqConnected ? "Healthy" : "Unhealthy",
        checks = new
        {
            postgresql = dbHealthy ? "Healthy" : "Unhealthy",
            rabbitmq = mqConnected ? "Healthy" : "Unhealthy"
        },
        timestamp = DateTimeOffset.UtcNow
    }, statusCode: statusCode);
});

app.Run();
