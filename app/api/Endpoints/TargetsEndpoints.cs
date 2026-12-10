namespace app.api.Endpoints
{
    public static class TargetsEndpoints
    {
        public static RouteGroupBuilder MapTargetsEndpoints(this RouteGroupBuilder app)
        {
            // Create target
            app.MapPost("/", () => "Create target");

            // Delete target
            app.MapDelete("/{id}", (int id) => $"Delete target {id}");

            // Get targets
            app.MapGet("/", () => "Get targets");

            // Get target by id
            app.MapGet("/{id}", (int id) => $"Get target {id}");

            // Latest checks of a target
            app.MapGet("/{id}/checks", (int id) => $"Latest checks of target {id}");

            return app;
        }
    }
}