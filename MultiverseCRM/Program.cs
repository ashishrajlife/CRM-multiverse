using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MultiverseCRM.Data;
using MultiverseCRM.Middleware;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;
using QuestPDF.Infrastructure;

QuestPDF.Settings.License = LicenseType.Community;
var builder = WebApplication.CreateBuilder(args);

// ─────────────────────────────────────────────────────────
//  Core services
// ─────────────────────────────────────────────────────────
builder.Services.AddControllersWithViews();
builder.Services.AddMemoryCache();

// ─────────────────────────────────────────────────────────
//  SaaS: tenant + password hasher
// ─────────────────────────────────────────────────────────
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantProvider, TenantProvider>();
// builder.Services.AddSingleton<IPasswordHasher, PasswordHasher>();

// ─────────────────────────────────────────────────────────
//  Database
// ─────────────────────────────────────────────────────────
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// ─────────────────────────────────────────────────────────
// Cookie + JWT Authentication[Mobile]
// ─────────────────────────────────────────────────────────

var jwtSettings = builder.Configuration.GetSection("JwtSettings");

var secretKey = jwtSettings["SecretKey"]
    ?? throw new InvalidOperationException("JWT SecretKey is missing.");

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = "MyCookieAuth";
        options.DefaultChallengeScheme = "MyCookieAuth";
        options.DefaultSignInScheme = "MyCookieAuth";
    })
    .AddCookie("MyCookieAuth", options =>
    {
        options.Cookie.Name = "MultiverseAuth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/Login";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
    })
    .AddJwtBearer("MobileJwt", options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtSettings["Issuer"],

            ValidateAudience = true,
            ValidAudience = jwtSettings["Audience"],

            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(secretKey)),

            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

// ─────────────────────────────────────────────────────────
//  Existing app services
// ─────────────────────────────────────────────────────────
builder.Services.AddScoped<ILookupService, LookupService>();
builder.Services.AddScoped<ITeamScopeService, TeamScopeService>();
builder.Services.AddScoped<ILeadImportExportService, LeadImportExportService>();
builder.Services.Configure<AppOptions>(builder.Configuration.GetSection("App"));
builder.Services.AddScoped<IActivityLogger, ActivityLogger>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.Configure<PropertyMatchWeights>(
builder.Configuration.GetSection("PropertyMatchWeights"));
builder.Services.AddScoped<IPropertyMatchService, PropertyMatchService>();
builder.Services.AddScoped<IFollowUpImportExportService, FollowUpImportExportService>();
builder.Services.AddScoped<IPlanLimitService, PlanLimitService>();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<INumberSequenceService, NumberSequenceService>();
builder.Services.AddScoped<IPdfService, PdfService>();
builder.Services.AddScoped<IAccessService, AccessService>();
builder.Services.AddScoped<IPlanFeatureService, PlanFeatureService>();
builder.Services.AddHttpClient();
builder.Services.AddScoped<ILeadIngestionService, LeadIngestionService>();
builder.Services.AddHostedService<AdsRollupBackgroundService>();
builder.Services.Configure<BroadcastSettings>(builder.Configuration.GetSection("BroadcastSettings"));
builder.Services.AddHostedService<MarketingBroadcastWorker>();
//Dev Mode uncomment to put production 
builder.Services.AddScoped<IMarketingChannelDispatcher, DevSimulatedChannelDispatcher>();
// builder.Services.AddHttpClient();
// builder.Services.Configure<ChannelProvidersConfig>(builder.Configuration.GetSection("ChannelProviders"));
// builder.Services.AddScoped<IMarketingChannelDispatcher, LiveGatewayChannelDispatcher>();
builder.Services.AddHttpClient<IPunchLocationResolver, NominatimPlaceResolver>(client =>
{
    client.BaseAddress = new Uri("https://nominatim.openstreetmap.org/");
    client.Timeout = TimeSpan.FromSeconds(6);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MultiverseCRM/1.0 (attendance-geocoder)");
});

// builder.Services ke saath (AddControllersWithViews ke aas-paas)
builder.Services.AddCors(options =>
{
    options.AddPolicy("LeadRatCors", policy =>
    {
        policy.SetIsOriginAllowed(_ => true)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

PermissionRegistry.ValidateAgainstModules();
RoleTemplates.ValidateAgainstRegistry();
// ─────────────────────────────────────────────────────────
//  Migrate + seed on startup
// ─────────────────────────────────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    db.Database.Migrate();

     await db.SyncRolePermissionsWithTemplatesAsync();

    // Fetch all existing tenants
    var tenantIds = db.Tenants
        .Select(t => t.Id)
        .ToList();

    // Seed lookup options separately for each tenant
    foreach (var tenantId in tenantIds)
    {
        LookupSeeder.Seed(db, tenantId);
    }
}

// ─────────────────────────────────────────────────────────
//  Pipeline
// ─────────────────────────────────────────────────────────
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseCors("LeadRatCors");
app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/mobile"))
    {
        var auth = await context.AuthenticateAsync("MobileJwt");
        if (auth.Succeeded) context.User = auth.Principal;
    }
    await next();
});
app.Use(async (context, next) =>
{
    var isSuperAdmin = context.User.FindFirst("IsSuperAdmin")?.Value == "true";
    var path = context.Request.Path.Value?.ToLower() ?? "";
    
    if (isSuperAdmin && 
        !path.StartsWith("/superadmin") && 
        !path.StartsWith("/account") &&
        !path.StartsWith("/css") && 
        !path.StartsWith("/js") && 
        !path.StartsWith("/lib"))
    {
        context.Response.Redirect("/SuperAdmin");
        return;
    }
    
    await next();
});
app.UseAuthorization();


// Background: notification pruning
_ = Task.Run(async () =>
{
    while (true)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cutoff = DateTime.UtcNow.AddDays(-60);
            await db.Notifications.Where(n => n.CreatedUtc < cutoff)
                .ExecuteDeleteAsync();
        }
        catch { }
        await Task.Delay(TimeSpan.FromHours(6));
    }
});
app.MapControllers();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Account}/{action=Login}/{id?}");

app.Run();