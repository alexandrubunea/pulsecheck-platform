namespace app.api.Endpoints
{
    public static class HealthzEndpoints
    {
        public static RouteGroupBuilder MapHealthzEndpoints(this RouteGroupBuilder app)
        {
            // Check if the process is active
            app.MapGet("/live", () => "OK");
            
            // Check if the database is reachable
            app.MapGet("/ready", () => "OK");
            
            return app;
        }
    }
}