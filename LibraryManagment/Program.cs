using LibraryManagement.API.Extensions;
using LibraryManagement.API.Middleware;
using LibraryManagement.Auth.Extensions;
using LibraryManagement.DataAccess.Extensions;
using LibraryManagement.Services.Extensions;
using Microsoft.OpenApi;
using Serilog;
using System.Text.Json.Serialization;

// Load RAZORPAY_* (and other) values from .env before configuration is built.
foreach (var envPath in new[]
{
    Path.Combine(Directory.GetCurrentDirectory(), ".env"),
    Path.Combine(Directory.GetCurrentDirectory(), "..", ".env"),
    // bin/Debug/netX.0 -> project -> solution (LibraryManagment_API/.env)
    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".env")),
})
{
    LoadDotEnv(envPath);
}

var builder = WebApplication.CreateBuilder(args);

// Prefer RAZORPAY_KEY_ID / RAZORPAY_KEY_SECRET env vars over empty appsettings placeholders
ApplyRazorpayEnvOverrides(builder.Configuration);

builder.Host.UseSerilog((context, services, logger) => logger
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/log-.txt", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });

    var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
        ?? [];

    options.AddPolicy("ProductionPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

builder.Services
    .AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Library Management API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste the access token returned by /api/auth/login"
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

builder.Services.AddDataAccessServices();
builder.Services.AddAuthServices(builder.Configuration);
builder.Services.AddApplicationServices(builder.Configuration);

var app = builder.Build();

await app.SeedAdminAsync();

if (!app.Environment.IsDevelopment()
    && string.Equals(app.Configuration["Payment:Provider"], "Mock", StringComparison.OrdinalIgnoreCase))
{
    app.Logger.LogWarning("Payment:Provider is Mock outside Development: seats can be booked WITHOUT real payment.");
}

// Request logging wraps the exception handler so it records the final status code (e.g. 409, not 500)
app.UseSerilogRequestLogging();
app.UseExceptionHandler();

var enableSwagger = app.Environment.IsDevelopment()
    || app.Configuration.GetValue("Swagger:Enabled", false);

if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Library Management API v1");
    });
}

if (app.Environment.IsDevelopment())
{
    app.UseCors("AllowAll");
}
else
{
    app.UseCors("ProductionPolicy");
}

app.UseHttpsRedirection();

app.UseMediaFiles();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

static void LoadDotEnv(string path)
{
    if (!File.Exists(path))
    {
        return;
    }

    foreach (var raw in File.ReadAllLines(path))
    {
        var line = raw.Trim();
        if (line.Length == 0 || line.StartsWith('#'))
        {
            continue;
        }

        var separator = line.IndexOf('=');
        if (separator <= 0)
        {
            continue;
        }

        var key = line[..separator].Trim();
        var value = line[(separator + 1)..].Trim().Trim('"').Trim('\'');
        if (key.Length == 0)
        {
            continue;
        }

        // Do not overwrite values already set in the process / hosting environment
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
        {
            Environment.SetEnvironmentVariable(key, value);
        }
    }
}

static void ApplyRazorpayEnvOverrides(ConfigurationManager configuration)
{
    var overrides = new Dictionary<string, string?>();
    var keyId = Environment.GetEnvironmentVariable("RAZORPAY_KEY_ID");
    var keySecret = Environment.GetEnvironmentVariable("RAZORPAY_KEY_SECRET");

    if (!string.IsNullOrWhiteSpace(keyId))
    {
        overrides["Payment:Razorpay:KeyId"] = keyId;
    }

    if (!string.IsNullOrWhiteSpace(keySecret))
    {
        overrides["Payment:Razorpay:KeySecret"] = keySecret;
    }

    if (overrides.Count > 0)
    {
        configuration.AddInMemoryCollection(overrides);
    }
}
