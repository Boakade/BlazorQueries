using Microsoft.AspNetCore.Components;

namespace Shared.Pages;

public partial class ProfilePanel
{
    [Parameter] public int Id { get; set; }
    [Parameter] public int Tick { get; set; }
    [Parameter] public bool Visible { get; set; }

    private QueryResult<UserDto> Profile =>
        UseQuery(UserQueries.ById(Id), Api.GetByIdAsync, UserQueries.AlwaysStale);
}
