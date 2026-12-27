using FeralBool.BlazorQuery;

namespace Shared.DirectoryPages;

public static class DirectoryQueries
{
    public static QueryKey<Person[]> All { get; } = new("users.all");
    public static QueryKey<Person[]> Favorites { get; } = new("users.favorites");
    public static QueryKey<int, Person> ById(int id) => new("users.by-id", id);
    public static QueryOptions<Person> Profile(int id, UserApi api) =>
        QueryOptions.Create(ById(id), api.GetByIdAsync, TimeSpan.FromMinutes(1));

    public static QueryKey<int, Team> Team(int id) => new("teams.by-id", id);
    public static QueryGroup Searches { get; } = new("users.search");
    public static QueryKey<UserFilter, UserPage> Search(UserFilter filter) => new(Searches.Name, filter);
}
