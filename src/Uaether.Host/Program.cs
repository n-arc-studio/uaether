using Serilog;
using Uaether.Host;
using Uaether.Host.Components;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, configuration) =>
    configuration.ReadFrom.Configuration(context.Configuration));

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddGrpc();
builder.Services.AddSingleton<UaetherBackend>();
builder.Services.AddSingleton<CallProgressTracker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UaetherBackend>());

var app = builder.Build();

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapGrpcService<AddressSpaceGrpcService>();
app.MapGrpcService<TelemetryGrpcService>();
app.MapGrpcService<DeviceGrpcService>();
app.MapGrpcService<MethodGrpcService>();
app.MapGrpcService<DiagnosticsGrpcService>();
app.MapGrpcService<FleetGrpcService>();

await app.RunAsync();
