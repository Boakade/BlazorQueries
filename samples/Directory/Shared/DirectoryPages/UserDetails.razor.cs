using FeralBool.BlazorQuery;
using Microsoft.AspNetCore.Components;

namespace Shared.DirectoryPages;

public partial class UserDetails
{
    [Parameter] public int Id { get; set; }

    private QueryResult<Person> Profile => UseQuery(DirectoryQueries.ById(Id), Api.GetByIdAsync);
}
