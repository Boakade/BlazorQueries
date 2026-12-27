using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Consumer;

public sealed class Profiles(NavigationManager navigation, HttpClient http)
{
    public int Calls { get; private set; }

    public Task<string> LoadAsync(int id, CancellationToken token)
    {
        Calls++;
        return http.GetStringAsync(navigation.ToAbsoluteUri($"api/profile/{id}"), token);
    }
}
