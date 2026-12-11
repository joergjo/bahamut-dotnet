using Bahamut.Bus.Nats;
using Bahamut.Contracts.Messaging;
using Bahamut.Presentation;
using Bahamut.Web;
using Bahamut.Web.Components;

// Bahamut web UI: live agent feed, mine map, safety officer inbox and presenter panel. Configuration: NATS_URL (default nats://localhost:4222).
// --no-llm: Ask answers with the template only (increment 27). --fill-answers [--scenario=name]: write the preset answers with
// the model and exit (no web server). --prepare-model [--check-only]: download and try the Foundry Local model and exit
// (decision 0023).
if (args.Contains("--fill-answers"))
{
    return await FillAnswers.RunAsync(args);
}

if (args.Contains("--prepare-model"))
{
    return await PrepareModel.RunAsync(args);
}

var noLlm = args.Contains("--no-llm");
var builder = WebApplication.CreateBuilder([.. args.Where(a => a != "--no-llm")]);
var natsUrl = builder.Configuration["NATS_URL"] ?? "nats://localhost:4222";

builder.Services.AddDemoSignIn();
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
builder.Services.AddSingleton(sp => AskService.Create(builder.Configuration, noLlm, sp.GetRequiredService<ILogger<AskService>>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Func<CancellationToken, Task<IEventBus>>>(
    _ => async ct => await NatsEventBus.ConnectAsync(natsUrl, BusPermissions.Web, ct));
builder.Services.AddHostedService<FeedListener>();
builder.Services.AddSingleton<IncidentRecords>(); // the incident report reads the record itself (increment 30a)

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

// Runs on the presenter's machine over plain HTTP (offline stage), so no HTTPS redirection or HSTS.
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets().AllowAnonymous();
app.MapDemoSignIn();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Logger.LogInformation("Ask with the model: {Ask}", app.Services.GetRequiredService<AskService>().Description);
app.Run();
return 0;
