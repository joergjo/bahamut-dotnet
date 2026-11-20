using Bahamut.Bus.Nats;
using Bahamut.Contracts.Messaging;
using Bahamut.Presentation;
using Bahamut.Web;
using Bahamut.Web.Components;

// Bahamut web UI: live agent feed, mine map, safety officer inbox and presenter panel. Configuration: NATS_URL (default nats://localhost:4222).
var builder = WebApplication.CreateBuilder(args);
var natsUrl = builder.Configuration["NATS_URL"] ?? "nats://localhost:4222";

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// One feed for all viewers: everyone sees the same bus. Per-viewer settings (filters) live in the page.
builder.Services.AddSingleton<Feed>();
builder.Services.AddSingleton<MineMap>();
builder.Services.AddSingleton<Inbox>();
builder.Services.AddSingleton<LiveControl>();
builder.Services.AddSingleton<KpiStrip>();
builder.Services.AddSingleton<ShowMode>();
builder.Services.AddSingleton<RevealQueue>(_ => new RevealQueue());
builder.Services.AddSingleton<RevealPump>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RevealPump>());
builder.Services.AddSingleton<BusPublisher>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Func<CancellationToken, Task<IEventBus>>>(
    _ => async ct => await NatsEventBus.ConnectAsync(natsUrl, "bahamut-web", ct));
builder.Services.AddHostedService<FeedListener>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

// Runs on the presenter's machine over plain HTTP (offline stage), so no HTTPS redirection or HSTS.
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
