var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

app.MapGet("/api/health", () => new
{
    status = "healthy",
    application = "Crew Voice"
});

app.Run();