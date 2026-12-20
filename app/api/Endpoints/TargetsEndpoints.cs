using PulseCheck.Shared;
using PulseCheck.Shared.Models;
using Microsoft.EntityFrameworkCore;
using PulseCheck.Shared.Utils;

namespace app.api.Endpoints
{
    public static class TargetsEndpoints
    {
        public static RouteGroupBuilder MapTargetsEndpoints(this RouteGroupBuilder app)
        {
            // Create target
            app.MapPost("/", async (CreateTargetRequest request, PulseDbContext dbContext, CancellationToken cancellationToken) =>
            {
                // Input validation
                if (!UrlValidator.TryValidate(request.Url, out var urlError))
                    return Results.BadRequest(urlError);
                
                if (string.IsNullOrWhiteSpace(request.Name))
                    return Results.BadRequest("Name is required.");
                
                if (request.IntervalInSeconds <= 0)
                    return Results.BadRequest("Interval must be greater than 0.");
                
                var target = new Target
                {
                    Id = Guid.NewGuid(),
                    Name = request.Name.Trim(),
                    Url = request.Url.Trim(),
                    IntervalSeconds = request.IntervalInSeconds,
                    CreatedAt = DateTime.UtcNow,
                    LastCheckedAt = DateTime.UtcNow
                };

                dbContext.Targets.Add(target);
                await dbContext.SaveChangesAsync(cancellationToken);

                return Results.Created($"/{target.Id}", target);
            });

            // Delete target
            app.MapDelete("/{id}", async (Guid id, PulseDbContext dbContext, CancellationToken cancellationToken) =>
            {
                // Input validation
                if (id == Guid.Empty)
                    return Results.BadRequest("Invalid target ID");

                var target = await dbContext.Targets
                    .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

                if (target == null)
                    return Results.NotFound();

                dbContext.Targets.Remove(target);
                await dbContext.SaveChangesAsync(cancellationToken);

                return Results.NoContent();
            });

            // Get targets
            app.MapGet("/", async (PulseDbContext dbContext, CancellationToken cancellationToken) =>
            {
                var targets = await dbContext.Targets
                .AsNoTracking()
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync(cancellationToken);

                return Results.Ok(targets);
            });

            // Get target by id
            app.MapGet("/{id}", async (Guid id, PulseDbContext dbContext, CancellationToken cancellationToken) =>
            {
                // Input validation
                if (id == Guid.Empty)
                    return Results.BadRequest("Invalid target ID");

                var target = await dbContext.Targets
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

                if (target == null)
                    return Results.NotFound();

                return Results.Ok(target);
            });

            // Latest checks of a target
            app.MapGet("/{id}/checks", async (Guid id, PulseDbContext dbContext, CancellationToken cancellationToken, int limit = 50) =>
            {
                // Input validation
                if (id == Guid.Empty)
                    return Results.BadRequest("Invalid target ID");

                if (limit <= 0 || limit > 200)
                    return Results.BadRequest("Invalid limit");
                
                // Check if the target exists
                var targetExists = await dbContext.Targets
                    .AsNoTracking()
                    .AnyAsync(x => x.Id == id, cancellationToken);

                if (!targetExists)
                    return Results.NotFound();

                // Get the latest checks for the target with the specified limit
                var checks = await dbContext.CheckResults
                        .AsNoTracking()
                        .Where(x => x.TargetId == id)
                        .OrderByDescending(x => x.CheckedAt)
                        .Take(limit)
                        .ToListAsync(cancellationToken);

                return Results.Ok(checks);
            });

            return app;
        }
    }
}

// DTOs
public sealed record CreateTargetRequest(
    string Name,
    string Url,
    uint IntervalInSeconds
);