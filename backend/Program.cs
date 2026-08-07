using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton<WebsiteProbe>();
builder.Services.AddHostedService<DataRetentionWorker>();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

app.UseCors();
app.UseSwagger();
app.UseSwaggerUI();

try
{
    await DatabaseMigrator.ApplyAsync(app.Configuration, app.Lifetime.ApplicationStopping);
}
catch (Exception exception)
{
    app.Logger.LogError(exception, "Database migration failed during startup.");
    throw;
}

app.MapGet("/", () => Results.Ok(new
{
    application = "VitrineFlow API",
    environment = app.Environment.EnvironmentName,
    status = "running"
}));

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapPost("/database/migrations/apply", async (IConfiguration configuration, CancellationToken cancellationToken) =>
    {
        try
        {
            var migrations = await DatabaseMigrator.ApplyAsync(configuration, cancellationToken);
            return Results.Ok(new { status = "ok", migrations });
        }
        catch (Exception exception)
        {
            return Results.Problem(
                title: "Database migration failed",
                detail: exception.Message,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    })
    .WithTags("Database")
    .WithSummary("Applies pending database migrations.");

app.MapGet("/database/migrations", async (IConfiguration configuration, CancellationToken cancellationToken) =>
    {
        try
        {
            var migrations = await DatabaseMigrator.ListAppliedAsync(configuration, cancellationToken);
            return Results.Ok(new { status = "ok", migrations });
        }
        catch (Exception exception)
        {
            return Results.Problem(
                title: "Could not list database migrations",
                detail: exception.Message,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    })
    .WithTags("Database")
    .WithSummary("Lists applied database migrations.");

app.MapPost("/test-businesses", async (
        HttpRequest httpRequest,
        IConfiguration configuration,
        CreateTestBusinessRequest request,
        CancellationToken cancellationToken) =>
    AutomationAuthorization.IsAuthorized(httpRequest, configuration)
        ? await BusinessRepository.CreateTestBusinessAsync(configuration, request, cancellationToken)
        : Results.Unauthorized())
    .WithTags("Test businesses")
    .WithSummary("Creates a fictitious local business with a mandatory source and obtained date.");

app.MapPost("/businesses/import", async (
        HttpRequest httpRequest,
        IConfiguration configuration,
        CreateTestBusinessRequest request,
        CancellationToken cancellationToken) =>
    AutomationAuthorization.IsAuthorized(httpRequest, configuration)
        ? await BusinessRepository.CreateTestBusinessAsync(configuration, request, cancellationToken)
        : Results.Unauthorized())
    .WithTags("Controlled imports")
    .WithSummary("Imports a fictitious business from an explicitly allowed local source type.");

app.MapGet("/test-businesses", BusinessRepository.ListTestBusinessesAsync)
    .WithTags("Test businesses")
    .WithSummary("Lists fictitious local businesses.");

app.MapGet("/test-businesses/{id:guid}", BusinessRepository.GetTestBusinessAsync)
    .WithTags("Test businesses")
    .WithSummary("Gets a fictitious local business by id.");

app.MapGet("/website-presence", WebsitePresenceRepository.ListAsync)
    .WithTags("Website presence")
    .WithSummary("Lists the latest persisted website presence state for each fictitious business.");

app.MapPost("/businesses/{businessId:guid}/website-checks", WebsitePresenceRepository.CheckAsync)
    .WithTags("Website presence")
    .WithSummary("Performs a lightweight and SSRF-safe website availability check and stores the evidence.");

app.MapGet("/leads/qualification", QualificationRepository.ListLatestAsync)
    .WithTags("Lead qualification")
    .WithSummary("Lists leads scored by investment capacity, digital need and sales ease.");

app.MapGet("/preview-queue", QualificationRepository.ListPreviewQueueAsync)
    .WithTags("Lead qualification")
    .WithSummary("Lists only leads qualified and manually reviewed for preview generation.");

app.MapPost("/leads/qualification/evaluate", (LeadQualificationInput input) =>
    Results.Ok(LeadQualificationEngine.Evaluate(input)))
    .WithTags("Lead qualification")
    .WithSummary("Evaluates a lead using observable business signals and manual confirmations.");

app.MapPost("/businesses/{businessId:guid}/qualification", async (
        HttpRequest httpRequest,
        IConfiguration configuration,
        Guid businessId,
        LeadQualificationInput input,
        CancellationToken cancellationToken) =>
    AutomationAuthorization.IsAuthorized(httpRequest, configuration)
        ? await QualificationRepository.EvaluateAndStoreAsync(configuration, businessId, input, cancellationToken)
        : Results.Unauthorized())
    .WithTags("Lead qualification")
    .WithSummary("Evaluates a fictitious business and persists the score, evidence and audit record.");

app.MapPost("/businesses/{businessId:guid}/qualification/review", QualificationRepository.ReviewAsync)
    .WithTags("Lead qualification")
    .WithSummary("Approves, rejects or defers the latest persisted qualification with an audit record.");

app.MapPost("/businesses/{businessId:guid}/previews", PreviewRepository.CreateAsync)
    .WithTags("Private previews")
    .WithSummary("Creates an expiring private preview for the latest approved qualification.");

app.MapGet("/previews/{token}", PreviewRepository.GetByTokenAsync)
    .WithTags("Private previews")
    .WithSummary("Returns non-sensitive content for a valid private preview token.");

app.MapGet("/contact-operations", ContactOperationsRepository.ListAsync)
    .WithTags("Contact operations")
    .WithSummary("Lists contact history and operational suppression entries.");

app.MapPost("/businesses/{businessId:guid}/contacts", ContactOperationsRepository.RecordAsync)
    .WithTags("Contact operations")
    .WithSummary("Records a contact event without sending any external message.");

app.MapPost("/businesses/{businessId:guid}/block", ContactOperationsRepository.BlockAsync)
    .WithTags("Contact operations")
    .WithSummary("Stops new actions and stores a minimal suppression hash.");

app.MapGet("/human-decisions", HumanDecisionRepository.ListAsync)
    .WithTags("Human decisions")
    .WithSummary("Lists persisted human decisions for every critical operational action.");

app.MapPost("/businesses/{businessId:guid}/human-decisions/{actionType}", HumanDecisionRepository.RecordAsync)
    .WithTags("Human decisions")
    .WithSummary("Persists an append-only approval, rejection or deferral with a required reason.");

app.MapGet("/businesses/{businessId:guid}/action-gates/{actionType}", HumanDecisionRepository.GetGateAsync)
    .WithTags("Human decisions")
    .WithSummary("Checks whether the latest persisted decision authorizes a critical action.");

app.MapPost("/data-retention/run", async (
        HttpRequest httpRequest,
        IConfiguration configuration,
        CancellationToken cancellationToken) =>
    AutomationAuthorization.IsAuthorized(httpRequest, configuration)
        ? Results.Ok(await DataRetentionRepository.RunAsync(
            configuration,
            DateTime.UtcNow,
            "local-api",
            cancellationToken))
        : Results.Unauthorized())
    .WithTags("Data retention")
    .WithSummary("Runs the documented data-retention policy immediately.");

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
