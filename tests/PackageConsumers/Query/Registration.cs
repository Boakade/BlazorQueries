using BlazorQueries;
using Microsoft.Extensions.DependencyInjection;

namespace Consumer;

public static class Registration
{
    public static void AddConsumer(this IServiceCollection services) =>
        services.AddScoped<HttpClient>().AddScoped<Profiles>().AddBlazorQueries();
}
