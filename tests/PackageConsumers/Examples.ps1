#requires -Version 7.2
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][string]$Work,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Config,
    [switch]$Baseline
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version Latest

function Read-Examples([string]$Document, [hashtable]$Sections) {
    $markdown = Get-Content -LiteralPath "$Root/docs/$Document" -Raw
    $files = @{}
    foreach ($heading in $Sections.Keys) {
        $pattern = '(?ms)^## ' + [regex]::Escape($heading) + '\r?\n(.*?)(?=^## |\z)'
        $section = [regex]::Match($markdown, $pattern)
        $blocks = [regex]::Matches($section.Groups[1].Value, '(?ms)^```(razor|csharp)\r?\n(.*?)^```\r?$')
        $names = @($Sections[$heading])
        if ($blocks.Count -ne $names.Count) { throw "Check example count in $Document under '$heading'." }
        for ($i = 0; $i -lt $names.Count; $i++) {
            $language = if ($names[$i].EndsWith('.razor')) { 'razor' } else { 'csharp' }
            $body = $blocks[$i].Groups[2].Value.TrimEnd()
            if (!$body -or $blocks[$i].Groups[1].Value -ne $language) {
                throw "Expected a $language example for $($names[$i]) in $Document."
            }
            $files.Add($names[$i], $body)
        }
    }
    if ([regex]::Matches($markdown, '(?m)^```(?:razor|csharp)\b').Count -ne $files.Count) {
        throw "Unmapped examples in $Document."
    }
    return $files
}

function Read-Blocks([string]$path, [int]$count) {
    $markdown = Get-Content -LiteralPath $path -Raw
    $blocks = [regex]::Matches($markdown, '(?ms)^```(?:razor|csharp)\r?\n(.*?)^```\r?$')
    if ($blocks.Count -ne $count) { throw "Review code blocks in $path." }
    foreach ($block in $blocks) { $block.Groups[1].Value.TrimEnd() }
}

$build = @('build','--no-restore','--disable-build-servers','--tl:off','-c','Release')
function Build-Examples([string]$Directory, [hashtable]$Files) {
    $pages = "$Directory/Components/Pages"
    New-Item -ItemType Directory -Path $pages -Force | Out-Null
    @"
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="BlazorQueries" Version="[$Version]" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath "$Directory/DirectoryApp.csproj"
    @'
@using DirectoryApp
@using Microsoft.AspNetCore.Components
@using Microsoft.AspNetCore.Components.Web
@using Microsoft.AspNetCore.Components.Forms
'@ | Set-Content -LiteralPath "$Directory/_Imports.razor"
    foreach ($name in $Files.Keys) {
        $body = $Files[$name]
        if ($Baseline) {
            $body = $body.Replace('using FeralBool.BlazorQuery', 'using BlazorQueries').Replace('AddBlazorQuery(', 'AddBlazorQueries(')
        }
        $path = "$pages/$name"
        switch ($name) {
            'Fixed.razor' { $body = "@inject IUserApi Api`n$body" }
            'DirectoryToolbar.razor' { $path = "$Directory/$name" }
            'Program.cs' {
                $path = "$Directory/$name"
                $body = $body.Replace('using BlazorQueries;', "using BlazorQueries;`nvar builder = WebApplication.CreateBuilder();")
            }
            'Read.cs' {
                $body = @"
using BlazorQueries;
namespace DirectoryApp;
static class Read
{
    static void Check(IQueryClient QueryClient, int id)
    {
        $body
    }
}
"@
            }
        }
        Set-Content -LiteralPath $path -Value $body
    }
    dotnet restore $Directory --configfile $Config --disable-build-servers
    if ($LASTEXITCODE) { throw "Restore failed in $Directory." }
    dotnet @build $Directory
    if ($LASTEXITCODE) { throw "Compilation failed in $Directory." }
}

if ($Baseline) {
    $book = Read-Examples 'blazor-examples.md' @{
        'Shared application types' = 'Models.cs','UserQueries.cs','Program.cs','_Imports.razor','Fixed.razor'
        'Cache-only read' = 'RecentUserLink.razor','UnreadBadge.razor'
        'One-time read' = 'UnreadSnapshot.razor'
        'Directory' = 'DirectoryPage.razor'
        'User details' = 'UserDetails.razor.cs','UserDetails.razor'
        'Prefetch on intent' = 'UserLink.razor'
        'Account overview' = 'AccountOverview.razor'
        'Search and paging' = 'UserSearch.razor','UserResults.razor'
        'Rename a user' = 'RenameUser.razor'
        'Remove a favorite' = 'Favorites.razor'
        'Refresh from an existing component' = 'DirectoryToolbar.razor'
    }
    $proposal = Read-Examples 'v1.0.md' @{
        'The first page' = '_Imports.razor','Fixed.razor','UserQueries.cs','UserDetails.razor.cs','UserDetails.razor'
        'Choosing a read' = 'Read.cs'
    }
    $proposal['Models.cs'] = $book['Models.cs']
    $api = Read-Blocks "$Root/docs/public-api.md" 12
    $contract = @{
        'Models.cs' = $book['Models.cs']
        'DirectoryPage.razor' = $api[0]
        'Details.razor' = "@inject IUserApi Api`n$($api[1])`n@code { [Parameter] public int Id { get; set; }`n$($api[2])`n}"
        'Program.cs' = "using BlazorQueries;`n$($api[3])"
        '_Imports.razor' = $api[4]
        'UserQueries.cs' = "using BlazorQueries;`nnamespace DirectoryApp;`n$($api[7])"
        'Read.cs' = $api[10]
    }
} else {
    $pages = Import-PowerShellDataFile "$PSScriptRoot/ExamplePages.psd1"
    $book = Read-Examples 'blazor-examples.md' $pages
    $book['Program.cs'] = "using BlazorQueries;`nbuilder.Services.AddBlazorQueries();"
    $book['Preview.razor'] = Get-Content -LiteralPath "$PSScriptRoot/Preview.razor" -Raw
    $book['PreviewModels.cs'] = Get-Content -LiteralPath "$PSScriptRoot/PreviewModels.cs.txt" -Raw

    $proposal = Read-Examples 'v1.0.md' @{
        'A query in code-behind' = 'UserDetails.razor','UserDetails.razor.cs'
        'Choosing a read' = 'Read.cs'
    }
    $api = Read-Blocks "$Root/docs/public-api.md" 11
    $contract = @{
        'Greeting.razor' = $api[0]
        'Unread.razor' = $api[1]
        'Program.cs' = "using BlazorQueries;`n$($api[2])"
        '_Imports.razor' = $api[3]
        'Keys.cs' = "using BlazorQueries;`n$($api[6])"
        'Read.cs' = $api[9]
    }
}
$proposal['Program.cs'] = "using BlazorQueries;`nbuilder.Services.AddBlazorQueries();"

Build-Examples "$Work/Proposal" $proposal
Build-Examples "$Work/Book" $book
Build-Examples "$Work/Contract" $contract
$readmePath = $Baseline ? "$Root/README.md" : "$env:NUGET_PACKAGES/blazorqueries/$Version/README.md"
if ($Baseline) {
    $registration, $imports, $page = Read-Blocks $readmePath 3
    $guideDirectory = "$Work/Todos"
    $component = 'TodoList.razor'
    $guide = Read-Examples 'todos.md' @{
        'Create the HTTP service' = 'TodoService.cs'
        'Register the service' = 'Program.cs'
        'Display and add todos' = $component
    }
    $guide['_Imports.razor'] = $imports
} else {
    $readme = Get-Content -LiteralPath $readmePath -Raw
    foreach ($heading in $pages.Keys) {
        $anchor = $heading.ToLowerInvariant().Replace(' ', '-')
        if (!$readme.Contains("blazor-examples.md#$anchor)")) {
            throw "Missing README link to '$heading'."
        }
    }
    $query, $mutation, $registration = Read-Blocks $readmePath 3
    $guideDirectory = "$Work/QuickStart"
    $component = 'Favorites.razor'
    $page = "$query`n$mutation"
    $guide = Read-Examples 'quick-start.md' @{
        'Add the favorites service' = 'FavoritesApi.cs','Program.cs'
        'Query and remove favorites' = $component
        'Try it' = 'FavoritesPage.razor'
    }
}
$readmeFiles = $guide.Clone()
$readmeFiles['Program.cs'] = $registration
$readmeFiles[$component] = $page
Build-Examples "$Work/Readme" $readmeFiles
Build-Examples $guideDirectory $guide
if ($Baseline) {
    Write-Output 'Compiled the v0.1.0 examples with the renamed imports and registration method.'
    return
}

@'
using BlazorQueries;
using PreviewFixtures;
static class Invalid
{
    static void Check(IQueryClient client) {
        _ = client.GetData(UserQueries.Searches);
        string? name = client.GetData(UserQueries.ById(42));
        client.SetData(UserQueries.Searches, 1);
        QueryOptions<string> query = QueryOptions.Create(UserQueries.ById(42), (id, ct) => Task.FromResult(new UserDto(id, "Ada", 1)));
        client.SetData(UserQueries.Profile(42, null!).Key, "wrong");
    }
}
abstract class InvalidForm : QueryComponentBase
{
    void Configure(IUserApi api)
    {
        Func<RenameRequest, QueryKey<string>> key = request => new("names");
        _ = UseMutationWithCacheUpdate<RenameRequest, UserDto>(api.RenameAsync, key);
    }
}
'@ | Set-Content -LiteralPath "$Work/Book/Invalid.cs"
$log = "$Work/reject.log"
$report = "$Work/Book/reject.sarif"
dotnet @build "$Work/Book" -p:ErrorLog=reject.sarif *> $log
if (!$LASTEXITCODE) { throw 'The compiler accepted the invalid calls.' }
if (!(Test-Path -LiteralPath $report)) { throw "Missing compiler diagnostics. See $log." }
$run = (Get-Content -LiteralPath $report -Raw | ConvertFrom-Json).runs[0]
$actual = foreach ($result in $run.results) {
    if ($result.level -eq 'error') {
        $file = $result.locations[0].resultFile
        "$(([uri]$file.uri).Segments[-1]) $($file.region.startLine) $($result.ruleId)"
    }
}
$expected = 'Invalid.cs 6 CS0411','Invalid.cs 7 CS0029','Invalid.cs 8 CS1503',
    'Invalid.cs 9 CS0029','Invalid.cs 10 CS0411','Invalid.cs 18 CS1503'
if (Compare-Object $expected @($actual)) {
    Get-Content -LiteralPath $log | Out-Host
    throw "Unexpected compiler errors in the invalid cache, query, or mutation examples. See $log."
}
Write-Output "Compiled the documented examples and verified all six type errors. See $log."
exit 0
