using JCDataExtractor.Application;
using JCDataExtractor.Services;
using JCDataExtractor.Web;
using JCDataExtractor.Web.Components;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddSingleton<MeetingImportService>();
var connectionString = builder.Configuration.GetConnectionString("Racing")
    ?? throw new InvalidOperationException(
        "Configure ConnectionStrings:Racing (environment variable ConnectionStrings__Racing) for SQL Server. JSON fallback is disabled.");
var database = new DBDataService(connectionString);
await database.InitializeAsync();
builder.Services.AddSingleton(database);
builder.Services.AddSingleton<IEntityProfileStore, SqlEntityProfileStore>();
builder.Services.AddSingleton<ProfileService>();
builder.Services.AddSingleton<EntityIndex>();
var snapshotDirectory = builder.Configuration["SnapshotDirectory"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "data", "snapshots");
if (!Path.IsPathRooted(snapshotDirectory))
{
    snapshotDirectory = Path.Combine(builder.Environment.ContentRootPath, snapshotDirectory);
}
builder.Services.AddSingleton<ISnapshotStore, SqlSnapshotStore>();
builder.Services.AddSingleton<IHistoricalRaceSource, HistoricalRaceSource>();
builder.Services.AddSingleton(services => new HistoricalImportService(
    services.GetRequiredService<IHistoricalRaceSource>(),
    services.GetRequiredService<ISnapshotStore>(),
    Path.Combine(snapshotDirectory, "..", "historical-imports.json")));
builder.Services.AddHostedService<HistoricalImportWorker>();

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
