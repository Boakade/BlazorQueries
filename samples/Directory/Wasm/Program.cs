using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Shared;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<Routes>("#app");
builder.Services.AddDirectory(builder.HostEnvironment.Environment == "DefaultFreshness");
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5218/") });
await builder.Build().RunAsync();
