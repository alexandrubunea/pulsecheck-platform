using PulseCheck.Shared;
using Microsoft.EntityFrameworkCore;

namespace app.api.Endpoints
{
    public static class HealthzEndpoints
    {
        public static RouteGroupBuilder MapHealthzEndpoints(this RouteGroupBuilder app)
        {
            // Check if the process is active
            app.MapGet("/live", async (PulseDbContext dbContext, CancellationToken cancellationToken) =>
            {
                return Results.Ok();
            });
            
            // Check if the database is reachable
            app.MapGet("/ready", async (PulseDbContext dbContext, CancellationToken cancellationToken) =>
            {
                var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);

                return canConnect 
                    ? Results.Ok()
                    : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            });
            
            return app;
        }
    }
}