using System.Threading.RateLimiting;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

var secretsDirectory = builder.Configuration["Configuration:SecretsDirectory"]
    ?? "/run/secrets";
builder.Configuration.AddKeyPerFile(secretsDirectory, optional: true);

var homologationErrors = HomologationPolicy.Validate(
    builder.Configuration,
    builder.Environment.EnvironmentName);
if (homologationErrors.Count > 0)
{
    throw new InvalidOperationException(
        $"Homologation configuration is unsafe: {string.Join(" ", homologationErrors)}");
}

var requireHttps = builder.Configuration.GetValue("AdminAuth:RequireHttps", false);
var trustForwardedHeaders = builder.Configuration.GetValue("Proxy:TrustForwardedHeaders", false);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddSingleton<WebsiteProbe>();
builder.Services.AddHostedService<DataRetentionWorker>();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("openstreetmap", client =>
    client.Timeout = TimeSpan.FromSeconds(12));
builder.Services.AddHttpClient("licensed-search", client =>
    client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient("google-places", client =>
    client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddTransient<GooglePlacesClient>();
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "VitrineFlow.Admin.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = requireHttps
            ? CookieSecurePolicy.Always
            : CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromHours(
            AdminCredentialPolicy.GetSessionHours(builder.Configuration));
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            if (!AdminCredentialPolicy.IsPrincipalCurrent(
                    context.Principal!,
                    builder.Configuration))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-VitrineFlow-CSRF";
    options.Cookie.Name = "VitrineFlow.Admin.Csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = requireHttps
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.SameAsRequest;
});
if (trustForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
            | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
    });
}
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("admin-login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 5,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(5)
            }));
    options.AddPolicy("openstreetmap-lookup", _ =>
        RateLimitPartition.GetFixedWindowLimiter(
            "openstreetmap",
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 1,
                QueueLimit = 0,
                Window = TimeSpan.FromSeconds(1)
            }));
    options.AddPolicy("official-source-import", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 120,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1)
            }));
    options.AddPolicy("licensed-domain-search", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.Name ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 10,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1)
            }));
    options.AddPolicy("trusted-enrichment", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.Name ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 10,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1)
            }));
});

var dataProtectionKeysPath = builder.Configuration["AdminAuth:DataProtectionKeysPath"];
if (!string.IsNullOrWhiteSpace(dataProtectionKeysPath))
{
    builder.Services
        .AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));
}
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy
            .WithOrigins(AdminCredentialPolicy.GetAllowedOrigin(builder.Configuration))
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials());
});

var app = builder.Build();

if (trustForwardedHeaders)
{
    app.UseForwardedHeaders();
}
app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";
    }

    var skipped = context.GetEndpoint()?.Metadata.GetMetadata<SkipAdminAntiforgeryMetadata>() is not null;
    if (AdminAntiforgeryPolicy.RequiresValidation(context.Request.Method, skipped))
    {
        try
        {
            await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new ApiError(
                "invalid_csrf_token",
                "The request could not be verified.",
                new[] { "Refresh the session and try again." }));
            return;
        }
    }

    await next();
});
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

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

app.MapGet("/auth/session", AdminAuthenticationEndpoints.GetSession)
    .AllowAnonymous()
    .WithTags("Admin authentication")
    .WithSummary("Returns the current admin session and a request verification token.");

app.MapPost("/auth/login", AdminAuthenticationEndpoints.LoginAsync)
    .AllowAnonymous()
    .RequireRateLimiting("admin-login")
    .WithTags("Admin authentication")
    .WithSummary("Starts the single-admin session after credential verification.");

app.MapPost("/auth/logout", async (HttpContext context) =>
        await AdminAuthenticationEndpoints.LogoutAsync(context))
    .RequireAuthorization()
    .WithTags("Admin authentication")
    .WithSummary("Ends the current admin session.");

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
    .RequireAuthorization()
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
    .RequireAuthorization()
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
    .WithMetadata(new SkipAdminAntiforgeryMetadata())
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
    .WithMetadata(new SkipAdminAntiforgeryMetadata())
    .WithTags("Controlled imports")
    .WithSummary("Imports a fictitious business from an explicitly allowed local source type.");

app.MapGet("/sources/status", (IConfiguration configuration) =>
        Results.Ok(RealSourcePolicy.GetStatus(configuration)))
    .RequireAuthorization()
    .WithTags("Real sources")
    .WithSummary("Reports readiness without exposing provider credentials.");

app.MapPost("/sources/cnpj/import", RealSourceEndpoints.ImportCnpjAsync)
    .WithMetadata(new SkipAdminAntiforgeryMetadata())
    .RequireRateLimiting("official-source-import")
    .WithTags("Real sources")
    .WithSummary("Imports one active business previously filtered from the official CNPJ open dataset.");

app.MapPost("/sources/openstreetmap/search", RealSourceEndpoints.SearchOpenStreetMapAsync)
    .RequireAuthorization()
    .RequireRateLimiting("openstreetmap-lookup")
    .WithTags("Real sources")
    .WithSummary("Performs one cached, user-triggered OpenStreetMap lookup for human confirmation.");

app.MapPost("/sources/licensed-search/domains", RealSourceEndpoints.SearchLicensedDomainsAsync)
    .RequireAuthorization()
    .RequireRateLimiting("licensed-domain-search")
    .WithTags("Real sources")
    .WithSummary("Returns transient domain candidates from a configured licensed search provider.");

app.MapPost("/sources/google-places/match", GooglePlacesEndpoints.MatchAsync)
    .RequireAuthorization()
    .RequireRateLimiting("trusted-enrichment")
    .WithTags("Real sources")
    .WithSummary("Returns transient identity candidates from Google Places; provider content is not persisted.");

app.MapGet("/enrichment-runs", TrustedEnrichmentPipeline.ListLatestAsync)
    .RequireAuthorization()
    .WithTags("Trusted enrichment")
    .WithSummary("Lists the latest traceable enrichment run for each business.");

app.MapGet("/enrichment-runs/{runId:guid}", TrustedEnrichmentPipeline.GetByRunIdAsync)
    .RequireAuthorization()
    .WithTags("Trusted enrichment")
    .WithSummary("Gets one enrichment run with evidence, confidence and field provenance.");

app.MapGet(
        "/businesses/{businessId:guid}/enrichment/latest",
        TrustedEnrichmentPipeline.GetLatestAsync)
    .RequireAuthorization()
    .WithTags("Trusted enrichment")
    .WithSummary("Gets the latest completed enrichment for one business.");

app.MapPost(
        "/businesses/{businessId:guid}/enrichment-runs",
        TrustedEnrichmentPipeline.RunSuppliedAsync)
    .RequireAuthorization()
    .RequireRateLimiting("trusted-enrichment")
    .WithTags("Trusted enrichment")
    .WithSummary("Persists supplied allowlisted evidence and automatically recomposes an eligible private preview.");

app.MapPost(
        "/businesses/{businessId:guid}/enrichment/automatic",
        TrustedEnrichmentPipeline.RunAutomaticAsync)
    .RequireAuthorization()
    .RequireRateLimiting("trusted-enrichment")
    .WithTags("Trusted enrichment")
    .WithSummary("Crosses stored trusted sources, optionally compares Google identity metadata and recomposes an eligible preview.");

app.MapGet("/test-businesses", BusinessRepository.ListTestBusinessesAsync)
    .RequireAuthorization()
    .WithTags("Test businesses")
    .WithSummary("Lists only fictitious imported businesses for the local test workflow.");

app.MapGet("/test-businesses/{id:guid}", BusinessRepository.GetTestBusinessAsync)
    .RequireAuthorization()
    .WithTags("Test businesses")
    .WithSummary("Gets a fictitious imported business by id for the local test workflow.");

app.MapGet("/businesses", BusinessRepository.ListBusinessesAsync)
    .RequireAuthorization()
    .WithTags("Controlled imports")
    .WithSummary("Lists fictitious and official-source businesses.");

app.MapGet("/businesses/{id:guid}", BusinessRepository.GetBusinessAsync)
    .RequireAuthorization()
    .WithTags("Controlled imports")
    .WithSummary("Gets a fictitious or official-source business by id.");

app.MapGet("/website-presence", WebsitePresenceRepository.ListAsync)
    .RequireAuthorization()
    .WithTags("Website presence")
    .WithSummary("Lists the latest persisted website presence state for each fictitious business.");

app.MapPost("/businesses/{businessId:guid}/website-checks", WebsitePresenceRepository.CheckAsync)
    .RequireAuthorization()
    .WithTags("Website presence")
    .WithSummary("Performs a lightweight and SSRF-safe website availability check and stores the evidence.");

app.MapGet("/leads/qualification", QualificationRepository.ListLatestAsync)
    .RequireAuthorization()
    .WithTags("Lead qualification")
    .WithSummary("Lists leads scored by investment capacity, digital need and sales ease.");

app.MapGet("/preview-queue", QualificationRepository.ListPreviewQueueAsync)
    .RequireAuthorization()
    .WithTags("Lead qualification")
    .WithSummary("Lists qualified and manually reviewed leads, including private preview capabilities, for the authenticated admin only.");

app.MapGet("/test-preview-queue", async (
        HttpRequest httpRequest,
        IConfiguration configuration,
        CancellationToken cancellationToken) =>
    AutomationAuthorization.IsAuthorized(httpRequest, configuration)
        ? await QualificationRepository.ListTestPreviewQueueAsync(configuration, cancellationToken)
        : Results.Unauthorized())
    .WithTags("Test businesses")
    .WithSummary("Lists only fictitious qualified leads for the local automation workflow.");

app.MapPost("/leads/qualification/evaluate", (LeadQualificationInput input) =>
    Results.Ok(LeadQualificationEngine.Evaluate(input)))
    .RequireAuthorization()
    .WithTags("Lead qualification")
    .WithSummary("Evaluates a lead using observable business signals and manual confirmations.");

app.MapPost(
        "/businesses/{businessId:guid}/qualification",
        QualificationRepository.EvaluateAndStoreAsync)
    .RequireAuthorization()
    .WithTags("Lead qualification")
    .WithSummary("Evaluates a business and persists the score, evidence and authenticated audit record.");

app.MapPost("/test-businesses/{businessId:guid}/qualification", async (
        HttpRequest httpRequest,
        IConfiguration configuration,
        Guid businessId,
        LeadQualificationInput input,
        CancellationToken cancellationToken) =>
    AutomationAuthorization.IsAuthorized(httpRequest, configuration)
        ? await QualificationRepository.EvaluateAndStoreTestAsync(configuration, businessId, input, cancellationToken)
        : Results.Unauthorized())
    .WithMetadata(new SkipAdminAntiforgeryMetadata())
    .WithTags("Test businesses")
    .WithSummary("Evaluates only a fictitious business for the local automation workflow.");

app.MapPost("/businesses/{businessId:guid}/qualification/review", QualificationRepository.ReviewAsync)
    .RequireAuthorization()
    .WithTags("Lead qualification")
    .WithSummary("Approves, rejects or defers the latest persisted qualification with an audit record.");

app.MapPost("/businesses/{businessId:guid}/previews", PreviewRepository.CreateAsync)
    .RequireAuthorization()
    .WithTags("Private previews")
    .WithSummary("Creates an expiring private preview for the latest approved qualification.");

app.MapGet("/previews/{token}", PreviewRepository.GetByTokenAsync)
    .WithTags("Private previews")
    .WithSummary("Returns non-sensitive content for a valid private preview token.");

app.MapPost("/previews/{previewId:guid}/review", PreviewRepository.ReviewAsync)
    .RequireAuthorization()
    .WithTags("Private previews")
    .WithSummary("Approves a ready preview or rejects it and revokes its access token.");

app.MapGet("/contact-operations", ContactOperationsRepository.ListAsync)
    .RequireAuthorization()
    .WithTags("Contact operations")
    .WithSummary("Lists contact history and operational suppression entries.");

app.MapPost("/businesses/{businessId:guid}/contacts", ContactOperationsRepository.RecordAsync)
    .RequireAuthorization()
    .WithTags("Contact operations")
    .WithSummary("Records a contact event without sending any external message.");

app.MapPost("/businesses/{businessId:guid}/block", ContactOperationsRepository.BlockAsync)
    .RequireAuthorization()
    .WithTags("Contact operations")
    .WithSummary("Stops new actions and stores a minimal suppression hash.");

app.MapGet("/commercial-pipeline", CommercialOperationsRepository.ListPipelineAsync)
    .RequireAuthorization()
    .WithTags("Commercial operations")
    .WithSummary("Lists the current commercial pipeline projection and its append-only history.");

app.MapPost(
        "/businesses/{businessId:guid}/commercial-pipeline",
        CommercialOperationsRepository.RecordPipelineEventAsync)
    .RequireAuthorization()
    .WithTags("Commercial operations")
    .WithSummary("Records a reviewed commercial pipeline transition without sending an external message.");

app.MapGet(
        "/communication-consents",
        CommercialOperationsRepository.ListAllConsentsAsync)
    .RequireAuthorization()
    .WithTags("Commercial consent")
    .WithSummary("Lists consent projections and append-only evidence history for the operations panel.");

app.MapGet(
        "/businesses/{businessId:guid}/communication-consents",
        CommercialOperationsRepository.ListConsentsAsync)
    .RequireAuthorization()
    .WithTags("Commercial consent")
    .WithSummary("Lists active communication consent by channel and its append-only evidence history.");

app.MapPost(
        "/businesses/{businessId:guid}/communication-consents",
        CommercialOperationsRepository.GrantConsentAsync)
    .RequireAuthorization()
    .WithTags("Commercial consent")
    .WithSummary("Persists a channel-specific consent grant with origin, date, categories and evidence.");

app.MapPost(
        "/businesses/{businessId:guid}/communication-consents/{channel}/revoke",
        CommercialOperationsRepository.RevokeConsentAsync)
    .RequireAuthorization()
    .WithTags("Commercial consent")
    .WithSummary("Appends a channel-specific or category-specific consent revocation.");

app.MapGet(
        "/commercial-responses",
        CommercialOperationsRepository.ListAllResponsesAsync)
    .RequireAuthorization()
    .WithTags("Commercial operations")
    .WithSummary("Lists manually recorded response history for the operations panel.");

app.MapGet(
        "/businesses/{businessId:guid}/commercial-responses",
        CommercialOperationsRepository.ListResponsesAsync)
    .RequireAuthorization()
    .WithTags("Commercial operations")
    .WithSummary("Lists manually recorded commercial responses; no external messages are sent.");

app.MapPost(
        "/businesses/{businessId:guid}/commercial-responses",
        CommercialOperationsRepository.RecordResponseAsync)
    .RequireAuthorization()
    .WithTags("Commercial operations")
    .WithSummary("Records an outcome; refusal closes the commercial path and opt-out applies global suppression.");

app.MapGet("/commercial-templates", CommercialOperationsRepository.ListTemplatesAsync)
    .RequireAuthorization()
    .WithTags("Commercial templates")
    .WithSummary("Lists immutable versions of initial email, follow-up and proposal templates and reviews.");

app.MapPost("/commercial-templates", CommercialOperationsRepository.CreateTemplateAsync)
    .RequireAuthorization()
    .WithTags("Commercial templates")
    .WithSummary("Creates a draft template version with required identity, reason and removal placeholders.");

app.MapPost(
        "/commercial-templates/{templateId:guid}/reviews",
        CommercialOperationsRepository.ReviewTemplateAsync)
    .RequireAuthorization()
    .WithTags("Commercial templates")
    .WithSummary("Appends an approval or rejection review to a commercial template version.");

app.MapPost(
        "/businesses/{businessId:guid}/commercial-templates/{templateId:guid}/preview",
        CommercialOperationsRepository.RenderTemplateAsync)
    .RequireAuthorization()
    .WithTags("Commercial templates")
    .WithSummary("Renders a preview from the latest-approved template without any external delivery.");

app.MapGet("/human-decisions", HumanDecisionRepository.ListAsync)
    .RequireAuthorization()
    .WithTags("Human decisions")
    .WithSummary("Lists persisted human decisions for every critical operational action.");

app.MapPost("/businesses/{businessId:guid}/human-decisions/{actionType}", HumanDecisionRepository.RecordAsync)
    .RequireAuthorization()
    .WithTags("Human decisions")
    .WithSummary("Persists an append-only approval, rejection or deferral with a required reason.");

app.MapGet("/businesses/{businessId:guid}/action-gates/{actionType}", async (
        HttpContext context,
        IConfiguration configuration,
        Guid businessId,
        string actionType,
        CancellationToken cancellationToken) =>
    AdminAuthenticationEndpoints.IsAdminOrAutomationAuthorized(context, configuration)
        ? await HumanDecisionRepository.GetGateAsync(
            configuration,
            businessId,
            actionType,
            cancellationToken)
        : Results.Unauthorized())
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
    .WithMetadata(new SkipAdminAntiforgeryMetadata())
    .WithTags("Data retention")
    .WithSummary("Runs the documented data-retention policy immediately.");

app.MapGet("/health/database", async (IConfiguration configuration, CancellationToken cancellationToken) =>
{
    try
    {
        var connectionString = DatabaseConnection.GetConnectionString(configuration);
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
