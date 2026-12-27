using Microsoft.Extensions.Caching.Memory;
using Shared.DirectoryPages;

namespace Server;

public static class DirectoryEndpoints
{
    private sealed class Demo
    {
        public Person[] People { get; } =
        [
            new(42, "Ada Lovelace", 1),
            new(43, "Alan Turing", 2),
            new(44, "Grace Hopper", 2),
            new(45, "Katherine Johnson", 1)
        ];
        public HashSet<int> Favorites { get; } = [42];
        public Dictionary<string, int> Calls { get; } = [];
    }

    public static void MapDirectory(this WebApplication app)
    {
        Team[] teams = [new(1, "Mathematics"), new(2, "Engineering")];
        var demos = new MemoryCache(new MemoryCacheOptions { SizeLimit = 256 });
        app.Lifetime.ApplicationStopped.Register(demos.Dispose);

        IResult Run(HttpRequest request, string operation, Func<Demo, IResult> action)
        {
            if (!Guid.TryParse(request.Headers["X-Directory"].ToString(), out var id))
            {
                return Results.BadRequest();
            }

            Demo demo;
            lock (demos)
            {
                demo = demos.GetOrCreate(id, entry =>
                {
                    entry.SetSize(1).SetSlidingExpiration(TimeSpan.FromHours(1));
                    return new Demo();
                })!;
            }
            lock (demo)
            {
                if (operation != "calls")
                {
                    demo.Calls[operation] = demo.Calls.GetValueOrDefault(operation) + 1;
                }

                return action(demo);
            }
        }

        app.MapGet("/api/calls", (HttpRequest req) =>
            Run(req, "calls", d => Results.Ok(new Dictionary<string, int>(d.Calls))));
        app.MapGet("/api/users", (HttpRequest req) =>
            Run(req, "directory", d => Results.Ok(d.People.ToArray())));
        app.MapGet("/api/users/{id:int}", (HttpRequest req, int id, bool fail = false) =>
            Run(req, "profile", d =>
            {
                if (fail)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                var person = d.People.FirstOrDefault(p => p.Id == id);
                return person is null ? Results.NotFound() : Results.Ok(person);
            }));
        app.MapGet("/api/teams/{id:int}", (HttpRequest req, int id) =>
            Run(req, "team", _ => teams.FirstOrDefault(t => t.Id == id) is { } team
                ? Results.Ok(team) : Results.NotFound()));
        app.MapGet("/api/users/search", (HttpRequest req, string term, int page) =>
            Run(req, "search", d =>
            {
                const int Size = 2;
                var matches = d.People.Where(p => p.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (page < 1 || page > matches.Length)
                {
                    return Results.Ok(new UserPage([], false));
                }

                var rows = matches.Skip((page - 1) * Size).Take(Size).ToArray();
                return Results.Ok(new UserPage(rows, page * Size < matches.Length));
            }));
        app.MapPut("/api/users/{id:int}", (HttpRequest req, int id, RenameRequest input) =>
            Run(req, "rename", d =>
            {
                if (input.Id != id || input.Name?.Trim() is not { Length: >= 2 and <= 80 } name)
                {
                    return Results.BadRequest();
                }

                var index = Array.FindIndex(d.People, p => p.Id == id);
                if (index < 0)
                {
                    return Results.NotFound();
                }

                d.People[index] = d.People[index] with { Name = name };
                return Results.Ok(d.People[index]);
            }));
        app.MapGet("/api/favorites", (HttpRequest req) =>
            Run(req, "favorites", d => Results.Ok(d.People.Where(p => d.Favorites.Contains(p.Id)).ToArray())));
        app.MapDelete("/api/favorites/{id:int}", (HttpRequest req, int id) =>
            Run(req, "remove", d => d.Favorites.Remove(id) ? Results.NoContent() : Results.NotFound()));
    }
}
