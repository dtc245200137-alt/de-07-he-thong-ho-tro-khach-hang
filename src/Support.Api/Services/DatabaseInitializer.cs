using Microsoft.EntityFrameworkCore;
using Support.Infrastructure.Data;

namespace Support.Api.Services;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, ILogger logger)
    {
        const int maxAttempts = 10;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<SupportDbContext>();
                await db.Database.EnsureCreatedAsync();
                logger.LogInformation("Database verified/initialized successfully on attempt {Attempt}", attempt);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                var delay = TimeSpan.FromSeconds(Math.Min(5, attempt * 2));
                logger.LogWarning(ex, "Database initialization attempt {Attempt}/{MaxAttempts} failed. Retrying in {DelaySeconds}s...",
                    attempt, maxAttempts, delay.TotalSeconds);
                await Task.Delay(delay);
            }
        }

        throw new InvalidOperationException("Could not initialize PostgreSQL database after multiple attempts.");
    }
}
