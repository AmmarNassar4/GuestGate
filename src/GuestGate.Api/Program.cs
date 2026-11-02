using GuestGate.Api.Data;
using GuestGate.Api.Endpoints;
using GuestGate.Api.Hubs;
using GuestGate.Api.Models;
using GuestGate.Api.Services;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Serilog.AspNetCore;

StartupDiagnostics.ConfigureSerilogSelfLog();

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    if (e.ExceptionObject is Exception ex) StartupDiagnostics.WriteFatal(ex);
};

TaskScheduler.UnobservedTaskException += (_, e) =>
{
    StartupDiagnostics.WriteFatal(e.Exception);
    e.SetObserved();
};

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<KioskOptions>(builder.Configuration.GetSection("Kiosk"));
builder.Services.Configure<ConsentRequestOptions>(builder.Configuration.GetSection("ConsentRequests"));
builder.Services.AddDbContext<AppDb>(o => o.UseSqlServer(
    builder.Configuration.GetConnectionString("Default"),
    sql => sql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null)));
builder.Services.AddSignalR();
builder.Services.AddCors(o =>
{
    var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
    o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials());
});

builder.Host.UseSerilog((ctx, services, lg) =>
{
    lg.ReadFrom.Configuration(ctx.Configuration)
      .ReadFrom.Services(services)
      .Enrich.FromLogContext()
      .Enrich.WithMachineName()
      .Enrich.WithProperty("Application", "GuestGate.Api");
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHostedService<SessionExpiryWorker>();
builder.Services.AddHostedService<ConsentExpiryWorker>();
builder.Services.AddScoped<IConsentPdfWriter, ConsentPdfWriter>();

if (builder.Configuration.GetValue<bool>("ConsentWatcher:FallbackEnabled"))
{
    builder.Services.AddHostedService<ConsentWatcher>();
}

var app = builder.Build();

app.UseSerilogRequestLogging(opts =>
{
    opts.EnrichDiagnosticContext = (IDiagnosticContext diag, HttpContext http) =>
    {
        diag.Set("ClientIP", http.Connection.RemoteIpAddress?.ToString() ?? string.Empty);
        diag.Set("UserAgent", http.Request.Headers.UserAgent.ToString() ?? string.Empty);
        diag.Set("RequestId", http.TraceIdentifier ?? string.Empty);
    };
});

// Database initialization must never take the API down: during an overlapped IIS
// recycle the outgoing worker can still hold locks on ConsentRequests, making the
// CREATE INDEX / DDL here fail transiently. Retry briefly, then start serving anyway
// and keep retrying in the background until it succeeds.
static async Task<bool> TryInitializeDatabaseAsync(IServiceProvider services, Microsoft.Extensions.Logging.ILogger logger, int attempts, TimeSpan delay, CancellationToken ct)
{
    for (var attempt = 1; attempt <= attempts; attempt++)
    {
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            await db.Database.EnsureCreatedAsync(ct);
            await ConsentSchemaInitializer.EnsureConsentRequestsTableAsync(db);
            await ConsentSchemaInitializer.EnsureConsentPdfTemplatesTableAsync(db);
            await ConsentPdfWriter.EnsureSeededAsync(db);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Database initialization attempt {Attempt}/{Attempts} failed.", attempt, attempts);
            if (attempt < attempts)
            {
                try { await Task.Delay(delay, ct); }
                catch (OperationCanceledException) { return false; }
            }
        }
    }

    return false;
}

if (!await TryInitializeDatabaseAsync(app.Services, app.Logger, attempts: 3, TimeSpan.FromSeconds(3), CancellationToken.None))
{
    app.Logger.LogError("Database initialization failed; starting the API anyway and retrying in the background.");
    _ = Task.Run(async () =>
    {
        var stopping = app.Lifetime.ApplicationStopping;
        while (!stopping.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(30), stopping); }
            catch (OperationCanceledException) { break; }

            if (await TryInitializeDatabaseAsync(app.Services, app.Logger, attempts: 1, TimeSpan.Zero, stopping))
            {
                app.Logger.LogInformation("Database initialization completed after background retry.");
                break;
            }
        }
    });
}

// Consent PDFs are no longer stored on disk (they are regenerated per download from
// the database). Purge any files left behind by older versions so nothing is retained
// and the static-file middleware never serves a stale copy.
try
{
    var legacyConsentsDir = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"), "consents");
    if (Directory.Exists(legacyConsentsDir))
    {
        var leftoverPdfs = Directory.GetFiles(legacyConsentsDir, "*.pdf");
        foreach (var pdf in leftoverPdfs) File.Delete(pdf);
        if (leftoverPdfs.Length > 0)
        {
            app.Logger.LogInformation("Deleted {Count} legacy consent PDF file(s) from {Directory}.", leftoverPdfs.Length, legacyConsentsDir);
        }
    }
}
catch (Exception ex)
{
    app.Logger.LogWarning(ex, "Failed to clean up legacy consent PDF files.");
}

app.UseSwagger();
app.UseSwaggerUI();
app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/consent", (HttpContext http) => Results.Redirect("/kiosk.html" + http.Request.QueryString));
app.MapHub<GuestHub>("/hubs/guest");

app.MapDiagnosticsEndpoints(app.Environment);
app.MapTemplatesEndpoints();
app.MapSessionManagementEndpoints();
app.MapGuestFlowEndpoints();
app.MapConsentsEndpoints();
app.MapKioskStateEndpoints();
app.MapPhoneEndpoints();
app.MapAdminConsentTemplatesEndpoints();

app.MapGet("/api/kiosk/screensaver", (IConfiguration cfg) =>
{
    var s = cfg.GetSection("Kiosk:Screensaver");
    var enabled = s.GetValue<bool>("Enabled");
    var interval = s.GetValue<int?>("IntervalMs") ?? Math.Max(1000, (s.GetValue<int?>("IdleSeconds") ?? 8) * 1000);
    var images = s.GetSection("Images").Get<string[]>() ?? Array.Empty<string>();
    if (images.Length == 0)
    {
        images = new[] { "/slides/1.jpg", "/slides/2.jpg", "/slides/3.jpg" };
    }
    var idle = cfg.GetValue<int?>("Kiosk:IdleToScreensaverMs") ?? Math.Max(1, s.GetValue<int?>("IdleSeconds") ?? 30) * 1000;
    return Results.Ok(new { enabled, interval, images, idleMs = idle });
});

app.Run();
