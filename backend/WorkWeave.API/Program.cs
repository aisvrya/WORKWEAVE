using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using WorkWeave.API.Auth;
using WorkWeave.API.Auth.Services;
using WorkWeave.API.Cli;
using WorkWeave.API.Data;
using WorkWeave.API.Data.Seeding;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Entities;
using WorkWeave.API.Middleware;
using WorkWeave.API.OpenApi;
using WorkWeave.API.Workflows.Ai;
using WorkWeave.API.Workflows.Analytics;
using WorkWeave.API.Workflows.Engine;
using WorkWeave.API.Workflows.Services;
using WorkWeave.API.Workflows.Sla;
using WorkWeave.API.Workflows.Validation;

const string AngularDevCorsPolicy = "AngularDevCors";

var isResetAdminPassword = args.Any(a =>
    string.Equals(a, "--reset-admin-password", StringComparison.OrdinalIgnoreCase));

var builderArgs = args
    .Where(a => !string.Equals(a, "--reset-admin-password", StringComparison.OrdinalIgnoreCase))
    .ToArray();

var builder = WebApplication.CreateBuilder(builderArgs);

builder.Services.AddControllersWithViews()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
});

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.Configure<SeedAdminOptions>(builder.Configuration.GetSection(SeedAdminOptions.SectionName));
builder.Services.Configure<WorkflowEngineOptions>(builder.Configuration.GetSection(WorkflowEngineOptions.SectionName));
builder.Services.Configure<SlaMonitorOptions>(builder.Configuration.GetSection(SlaMonitorOptions.SectionName));
builder.Services.Configure<AnalyticsOptions>(builder.Configuration.GetSection(AnalyticsOptions.SectionName));
builder.Services.Configure<WeaveAiOptions>(builder.Configuration.GetSection(WeaveAiOptions.SectionName));

var connectionString = ResolveSqlServerConnectionString(builder.Configuration);

builder.Services.AddDbContext<WorkWeaveDbContext>(options =>
{
    var effectiveConnectionString = string.IsNullOrWhiteSpace(connectionString)
        ? "Server=localhost,1433;Database=WorkWeaveDb;User Id=sa;TrustServerCertificate=True;"
        : connectionString;

    options.UseSqlServer(effectiveConnectionString, sqlOptions =>
        sqlOptions.EnableRetryOnFailure(maxRetryCount: 3));
});

builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddSingleton<IWorkflowGraphValidator, WorkflowGraphValidator>();
builder.Services.AddScoped<IWorkflowDefinitionService, WorkflowDefinitionService>();
builder.Services.AddSingleton<IConditionEvaluator, ConditionEvaluator>();
builder.Services.AddSingleton<ITransitionResolver, TransitionResolver>();
builder.Services.AddScoped<IWorkflowExecutionStore, EfWorkflowExecutionStore>();
builder.Services.AddScoped<IWorkflowEngineService, WorkflowEngineService>();
builder.Services.AddScoped<IHumanTaskService, HumanTaskService>();
builder.Services.AddScoped<ISlaMonitorService, SlaMonitorService>();
builder.Services.AddScoped<IProcessIntelligenceStore, EfProcessIntelligenceStore>();
builder.Services.AddScoped<IProcessIntelligenceService, ProcessIntelligenceService>();
builder.Services.AddHttpClient();
builder.Services.AddScoped<IAiWorkflowProvider, GeminiAiWorkflowProvider>();
builder.Services.AddScoped<IAiWorkflowProvider, OllamaAiWorkflowProvider>();
builder.Services.AddScoped<IAiWorkflowProvider, LocalHeuristicAiWorkflowProvider>();
builder.Services.AddScoped<IWeaveAiWorkflowGenerator, WeaveAiWorkflowGenerator>();
builder.Services.AddHostedService<DatabaseSeedHostedService>();
builder.Services.AddHostedService<SlaMonitorHostedService>();

var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
var jwtOptions = jwtSection.Get<JwtOptions>() ?? new JwtOptions();
var hasValidSigningKey = !string.IsNullOrWhiteSpace(jwtOptions.SigningKey)
    && Encoding.UTF8.GetByteCount(jwtOptions.SigningKey) >= 32;

var signingKeyBytes = hasValidSigningKey
    ? Encoding.UTF8.GetBytes(jwtOptions.SigningKey)
    : RandomNumberGenerator.GetBytes(32);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
            ClockSkew = TimeSpan.FromMinutes(1),
            RoleClaimType = ClaimTypes.Role,
            NameClaimType = ClaimTypes.NameIdentifier
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AuthorizationPolicies.AuthenticatedUser, policy =>
        policy.RequireAuthenticatedUser());
    options.AddPolicy(AuthorizationPolicies.AdminOnly, policy =>
        policy.RequireRole(SystemRoles.Admin));
    options.AddPolicy(AuthorizationPolicies.EmployeeOnly, policy =>
        policy.RequireRole(SystemRoles.Employee));
    options.AddPolicy(AuthorizationPolicies.ApproverOnly, policy =>
        policy.RequireRole(SystemRoles.Approver));
    options.AddPolicy(AuthorizationPolicies.ApproverOrAdmin, policy =>
        policy.RequireRole(SystemRoles.Approver, SystemRoles.Admin));
});

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>() ?? ["http://localhost:4200"];

builder.Services.AddCors(options =>
{
    options.AddPolicy(AngularDevCorsPolicy, policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

if (isResetAdminPassword)
{
    Environment.ExitCode = await AdminPasswordResetCli.RunAsync(app.Services);
    return;
}

if (!hasValidSigningKey)
{
    app.Logger.LogWarning(
        "Jwt__SigningKey is missing or shorter than 32 bytes. Configure Jwt__SigningKey via environment variables before issuing or validating JWTs.");
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "WorkWeave API v1");
        options.DisplayRequestDuration();
    });
    app.UseCors(AngularDevCorsPolicy);
}
else
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapControllerRoute(
    name: "mvc",
    pattern: "mvc/{controller=Diagnostics}/{action=Index}/{id?}");

app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        var payload = new
        {
            status = report.Status.ToString(),
            timestampUtc = DateTime.UtcNow,
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new
                {
                    status = entry.Value.Status.ToString(),
                    description = entry.Value.Description
                })
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(payload));
    }
});

app.Run();

static string? ResolveSqlServerConnectionString(IConfiguration configuration)
{
    var configured = configuration.GetConnectionString("DefaultConnection");
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return configured;
    }

    var password = configuration["MSSQL_SA_PASSWORD"];
    if (string.IsNullOrWhiteSpace(password))
    {
        return null;
    }

    var host = configuration["MSSQL_HOST"] ?? "localhost";
    var port = configuration["MSSQL_PORT"] ?? "1433";
    var database = configuration["MSSQL_DATABASE"] ?? "WorkWeaveDb";
    var user = configuration["MSSQL_USER"] ?? "sa";

    var csBuilder = new SqlConnectionStringBuilder
    {
        DataSource = $"{host},{port}",
        InitialCatalog = database,
        UserID = user,
        Password = password,
        TrustServerCertificate = true
    };
    csBuilder["Encrypt"] = "Optional";

    return csBuilder.ConnectionString;
}

internal sealed class DatabaseHealthCheck(WorkWeaveDbContext dbContext, IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var configuredConnection = configuration.GetConnectionString("DefaultConnection");
        var passwordFallback = configuration["MSSQL_SA_PASSWORD"];
        if (string.IsNullOrWhiteSpace(configuredConnection) && string.IsNullOrWhiteSpace(passwordFallback))
        {
            return HealthCheckResult.Unhealthy("SQL Server connection string is not configured.");
        }

        try
        {
            var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? HealthCheckResult.Healthy("SQL Server connection succeeded.")
                : HealthCheckResult.Unhealthy("SQL Server is unreachable.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy($"SQL Server health check failed: {ex.GetType().Name}");
        }
    }
}
