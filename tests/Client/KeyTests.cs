namespace FeralBool.BlazorQuery.Client.Tests;

public class KeyTests
{
    private sealed record Filter(string Search, int Page);

    [Fact]
    public void Equal_arguments_match_through_both_base_types()
    {
        QueryKey<string> key = new QueryKey<Filter, string>("users", new("Ada", 3));
        QueryTarget equal = new QueryKey<Filter, string>("users", new("Ada", 3));
        Assert.True(key == equal);
        Assert.Contains(equal, new HashSet<QueryTarget> { key });
        Assert.Equal(new QueryGroup("users"), new QueryGroup("users"));
    }

    [Fact]
    public void Name_argument_and_both_types_are_part_of_identity()
    {
        QueryTarget[] keys =
        [
            new QueryKey<int, string>("users", 1),
            new QueryKey<int, string>("users", 2),
            new QueryKey<long, string>("users", 1),
            new QueryKey<int, string>("Users", 1),
            new QueryKey<int, object>("users", 1),
            new QueryKey<string>("users"),
            new QueryGroup("users"),
            new QueryKey<int[], string>("users", [1]),
            new QueryKey<int[], string>("users", [1])
        ];
        Assert.Equal(keys.Length, keys.Distinct().Count());
    }

    [Fact]
    public void Invalid_names_and_null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => new QueryKey<int>(null!));
        Assert.Throws<ArgumentException>(() => new QueryGroup("  "));
        Assert.Throws<ArgumentException>(() => new QueryKey<int, bool>("", 42));
        Assert.Throws<ArgumentNullException>(() => new QueryKey<string, int>("name", null!));
    }
}
