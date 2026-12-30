using Harp.Hobgoblin.App;
using Harp.Hobgoblin.App.Devices;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
if (OperatingSystem.IsBrowser()) builder.Services.AddScoped<HobgoblinSession>();
var host = builder.Build();
if (OperatingSystem.IsBrowser()) await host.Services.GetRequiredService<HobgoblinSession>().InitializeAsync();
await host.RunAsync();
