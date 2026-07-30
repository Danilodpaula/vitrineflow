using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

app.UseCors();
app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/", () => Results.Ok(new
{
    application = "VitrineFlow API",
    environment = app.Environment.EnvironmentName,
    status = "running"
}));

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/leads/qualification", () => Results.Ok(LeadQualificationSamples.GetQualifiedLeads()))
    .WithTags("Lead qualification")
    .WithSummary("Lists leads scored by investment capacity, digital need and sales ease.");

app.MapGet("/preview-queue", () =>
    {
        var leads = LeadQualificationSamples
            .GetQualifiedLeads()
            .Where(lead => lead.Decision.CanEnterPreviewQueue);

        return Results.Ok(leads);
    })
    .WithTags("Lead qualification")
    .WithSummary("Lists only leads qualified and manually reviewed for preview generation.");

app.MapPost("/leads/qualification/evaluate", (LeadQualificationInput input) =>
    Results.Ok(LeadQualificationEngine.Evaluate(input)))
    .WithTags("Lead qualification")
    .WithSummary("Evaluates a lead using observable business signals and manual confirmations.");

app.MapGet("/health/database", async (IConfiguration configuration, CancellationToken cancellationToken) =>
{
    var connectionString = configuration.GetConnectionString("DefaultConnection");

    if (string.IsNullOrWhiteSpace(connectionString))
    {
        return Results.Problem("Database connection string is not configured.", statusCode: 500);
    }

    try
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync(cancellationToken);

        return Results.Ok(new { status = "healthy", database = "postgresql" });
    }
    catch (Exception exception)
    {
        return Results.Problem(
            title: "Database connection failed",
            detail: exception.Message,
            statusCode: 503);
    }
});

app.Run();
