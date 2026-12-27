using Consumer;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddConsumer();
var app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapGet("/api/profile/42", () => "Ada");
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
