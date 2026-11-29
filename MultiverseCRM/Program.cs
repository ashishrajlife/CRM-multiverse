using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Services;
using MultiverseCRM.Services.Options;
using MultiverseCRM.ViewModels;

var builder = WebApplication.CreateBuilder(args);

// Add services
builder.Services.AddControllersWithViews();

// Database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// Cookie Authentication
builder.Services.AddAuthentication("MyCookieAuth").AddCookie("MyCookieAuth", options =>
{
    options.Cookie.Name = "MultiverseAuth";
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/Login";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
});
builder.Services.AddMemoryCache();
builder.Services.AddScoped<ILookupService,LookupService>();
builder.Services.AddScoped<ILeadImportExportService,LeadImportExportService>();
builder.Services.Configure<AppOptions>(builder.Configuration.GetSection("App"));
builder.Services.AddScoped<IActivityLogger, ActivityLogger>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.Configure<PropertyMatchWeights>(
builder.Configuration.GetSection("PropertyMatchWeights"));
builder.Services.AddScoped<IPropertyMatchService, PropertyMatchService>();
builder.Services.AddScoped<ILeadIngestionService, LeadIngestionService>();
builder.Services.AddScoped<ISheetRowTracker, SheetRowTracker>();
builder.Services.AddScoped<ILeadSourceAdapter, GoogleSheetLeadSourceAdapter>();
builder.Services.AddSingleton<LeadSyncJob>();

builder.Services.AddSingleton<ILeadSyncJob>(
    sp => sp.GetRequiredService<LeadSyncJob>());
builder.Services.AddHostedService(
    sp => sp.GetRequiredService<LeadSyncJob>());

// Config binding
builder.Services.Configure<LeadSourceOptions>(
    builder.Configuration.GetSection(LeadSourceOptions.SectionName));

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MultiverseCRM.Data.AppDbContext>();
    db.Database.Migrate();                       // must be migrations, not EnsureCreated
    MultiverseCRM.Data.LookupSeeder.Seed(db);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();
// Optional: prune notifications older than 60 days every 6h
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
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Account}/{action=Login}/{id?}");

app.Run();