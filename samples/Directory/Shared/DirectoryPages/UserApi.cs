using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Shared.DirectoryPages;

public sealed record Person(int Id, string Name, int TeamId);
public sealed record Team(int Id, string Name);
public sealed record UserFilter(string Term, int Page);
public sealed record UserPage(Person[] Items, bool HasNext);
public sealed record RenameRequest(int Id, string Name);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Person[]))]
[JsonSerializable(typeof(Team))]
[JsonSerializable(typeof(UserPage))]
[JsonSerializable(typeof(RenameRequest))]
internal partial class DirectoryJson : JsonSerializerContext { }

public sealed class UserApi
{
    private readonly HttpClient _http;
    private TaskCompletionSource? _pause;
    private int _profileCalls;
    public Guid DemoId { get; } = Guid.NewGuid();
    public int ProfileCalls => Volatile.Read(ref _profileCalls);
    public bool FailProfiles { get; set; }
    public bool Paused => _pause is not null;

    public UserApi(HttpClient http)
    {
        _http = http;
        http.DefaultRequestHeaders.Add("X-Directory", DemoId.ToString());
    }

    public void TogglePause()
    {
        if (_pause is null)
        {
            _pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return;
        }

        _pause.SetResult();
        _pause = null;
    }

    public Task<Person[]> GetAllAsync(CancellationToken ct) =>
        GetAsync("api/users", DirectoryJson.Default.PersonArray, ct);

    public Task<Person[]> GetFavoritesAsync(CancellationToken ct) =>
        GetAsync("api/favorites", DirectoryJson.Default.PersonArray, ct);

    public async Task<Person> RenameAsync(RenameRequest request, CancellationToken ct)
    {
        if (_pause is { } gate)
        {
            await gate.Task.WaitAsync(ct);
        }

        using var response = await _http.PutAsJsonAsync($"api/users/{request.Id}", request,
            DirectoryJson.Default.RenameRequest, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(DirectoryJson.Default.Person, ct)
            ?? throw new HttpRequestException("Missing saved profile.");
    }

    public async Task RemoveFavoriteAsync(int id, CancellationToken ct)
    {
        if (_pause is { } gate)
        {
            await gate.Task.WaitAsync(ct);
        }

        using var response = await _http.DeleteAsync($"api/favorites/{id}", ct);
        response.EnsureSuccessStatusCode();
    }

    public Task<Person> GetByIdAsync(int id, CancellationToken ct)
    {
        Interlocked.Increment(ref _profileCalls);
        var fault = FailProfiles ? "?fail=true" : "";
        return GetAsync($"api/users/{id}{fault}", DirectoryJson.Default.Person, ct);
    }

    public Task<Team> GetTeamAsync(int id, CancellationToken ct) =>
        GetAsync($"api/teams/{id}", DirectoryJson.Default.Team, ct);

    public Task<UserPage> SearchAsync(UserFilter filter, CancellationToken ct) =>
        GetAsync($"api/users/search?term={Uri.EscapeDataString(filter.Term)}&page={filter.Page}",
            DirectoryJson.Default.UserPage, ct);

    private async Task<T> GetAsync<T>(string path, JsonTypeInfo<T> type, CancellationToken ct) where T : class =>
        await _http.GetFromJsonAsync(path, type, ct) ?? throw new HttpRequestException("Missing response body.");
}
