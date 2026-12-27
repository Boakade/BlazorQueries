using Microsoft.AspNetCore.Components.Server.Circuits;
using Server;
using Shared;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddDirectory(builder.Configuration.GetValue<bool>("Directory:UseDefaultFreshness"));
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5218/") });
builder.Services.AddCors();
builder.Services.AddScoped<CircuitHandler, ConnectionLog>();

var app = builder.Build();
app.UseCors(policy => policy.WithOrigins("http://127.0.0.1:5219")
    .WithMethods("GET", "PUT", "DELETE").WithHeaders("Content-Type", "X-Directory"));
app.MapDirectory();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(Routes).Assembly);
app.Run();
