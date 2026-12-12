using Microsoft.EntityFrameworkCore;
using PulseCheck.Api.Models;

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
                if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Url) || request.IntervalInSeconds <= 0)
                    return Results.BadRequest("Invalid input");
                
                // Validate URL format
                if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uriResult) || (uriResult.Scheme != Uri.UriSchemeHttp && uriResult.Scheme != Uri.UriSchemeHttps))
                    return Results.BadRequest("Invalid URL");
                
                var target = new Target
                {
                    Id = Guid.NewGuid(),
                    Name = request.Name.Trim(),
                    Url = request.Url.Trim(),
                    IntervalSeconds = request.IntervalInSeconds,
                    CreatedAt = DateTime.UtcNow
                };

                dbContext.Targets.Add(target);
                await dbContext.SaveChangesAsync(cancellationToken);

                return Results.Created($"/{target.Id}", target);
            });

            // Delete target
            app.MapDelete("/{id}", (int id) => $"Delete target {id}");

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
            app.MapGet("/{id}", (int id) => $"Get target {id}");

            // Latest checks of a target
            app.MapGet("/{id}/checks", (int id) => $"Latest checks of target {id}");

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