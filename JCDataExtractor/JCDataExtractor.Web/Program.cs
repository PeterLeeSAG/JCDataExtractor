using JCDataExtractor.Application;
using JCDataExtractor.Data;
using JCDataExtractor.Web;
using JCDataExtractor.Web.Components;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddSingleton<MeetingImportService>();
builder.Services.AddSingleton<ProfileService>();
builder.Services.AddSingleton<EntityIndex>();
builder.Services.AddSingleton<AnalysisService>();
// Storage: SQL Server (Dapper) when a connection string is configured,
// otherwise JSON files. Same ISnapshotStore either way.
var sqlConnectionString = builder.Configuration.GetConnectionString("JCDataExtractor");
if (!string.IsNullOrWhiteSpace(sqlConnectionString))
{
    builder.Services.AddSingleton<ISnapshotStore>(new SqlSnapshotStore(sqlConnectionString));
}
else
{
    var snapshotDirectory = builder.Configuration["SnapshotDirectory"]
        ?? Path.Combine(builder.Environment.ContentRootPath, "data", "snapshots");
    if (!Path.IsPathRooted(snapshotDirectory))
    {
        snapshotDirectory = Path.Combine(builder.Environment.ContentRootPath, snapshotDirectory);
    }
    builder.Services.AddSingleton<ISnapshotStore>(new JsonSnapshotStore(snapshotDirectory));
}

builder.Services.Configure<ScheduledImportOptions>(
    builder.Configuration.GetSection("ScheduledImport"));
builder.Services.AddSingleton<ScheduledImportStatus>();
builder.Services.AddHostedService<ScheduledImportService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
