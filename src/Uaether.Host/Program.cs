using Uaether.Host;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<UaetherWorker>();

var host = builder.Build();
await host.RunAsync();
