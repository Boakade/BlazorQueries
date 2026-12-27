#requires -Version 7.2
[CmdletBinding()]
param(
    [switch]$Doctor,
    [string]$Assembly,
    [switch]$ClientOnly
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version Latest
$root = (Get-Location).Path
$book = Get-Content -LiteralPath 'docs/blazor-examples.md' -Raw
$api = Get-Content -LiteralPath 'docs/public-api.md' -Raw
$revision = git rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'Run from the FeralBool.BlazorQuery repository root.' }
$sdk = dotnet --list-sdks | Where-Object { $_ -match '^10\.0\.\d+ ' } | Select-Object -Last 1
if (!$sdk) { throw 'Install the .NET 10 SDK with the Razor and ASP.NET Core targeting packs.' }
$sdk = $sdk.Split(' ')[0]
$mode = 'contract'
if ($ClientOnly -and !$Assembly) { throw '-ClientOnly requires a built implementation via -Assembly.' }
if ($Assembly) {
    $Assembly = (Resolve-Path -LiteralPath $Assembly).Path
    if ([Reflection.AssemblyName]::GetAssemblyName($Assembly).Name -cne 'FeralBool.BlazorQuery') {
        throw 'Expected an implementation assembly named FeralBool.BlazorQuery.'
    }
    $mode = if ($ClientOnly) { 'client' } else { 'assembly' }
}
$inputs = @('docs/public-api.md','docs/blazor-examples.md',"$PSScriptRoot/verify.ps1","$PSScriptRoot/surface.cs.txt","$PSScriptRoot/consumer.cs.txt")
if ($Assembly) { $inputs += $Assembly }
$hashes = Get-FileHash -LiteralPath $inputs | ForEach-Object { "$($_.Hash) $($_.Path)" }
$pages = [ordered]@{
    'Shared application types' = 'Models.cs','UserQueries.cs','Register.cs','_Imports.razor','Fixed.razor'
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

function Get-Examples([string]$markdown, [string]$heading) {
    $section = [regex]::Match($markdown, '(?ms)^## ' + [regex]::Escape($heading) + '\r?\n(.*?)(?=^## |\z)')
    if (!$section.Success) { throw "Missing heading $heading" }
    [regex]::Matches($section.Groups[1].Value, '(?ms)^```(?:csharp|razor)\r?\n(.*?)^```\r?$') |
        ForEach-Object { $_.Groups[1].Value.TrimEnd() }
}

$files = [ordered]@{}
foreach ($heading in $pages.Keys) {
    $snippets = @(Get-Examples $book $heading)
    $names = @($pages[$heading])
    if ($snippets.Count -ne $names.Count) { throw "Check the example map for $heading" }
    for ($i=0; $i -lt $names.Count; $i++) { $files[$names[$i]] = $snippets[$i] }
}
$client = @(Get-Examples $api 'IQueryClient')[0]
if (!$client.Contains('T? GetData<T>(QueryKey<T> key)')) { throw 'Check the GetData contract.' }
if ($ClientOnly) {
    $files = [ordered]@{'Models.cs'=$files['Models.cs'];'UserQueries.cs'=$files['UserQueries.cs']}
}
$identity = "mode=$mode sdk=$sdk HEAD=$revision examples=$($files.Count)"
Write-Output $identity
if ($Doctor) {
    $hashes
    git status --short -- docs .agents/skills/verify
    Write-Output "READY for $mode verification"
    exit 0
}

$proof = Join-Path $root ('.audit/verify/' + [guid]::NewGuid().ToString('N'))
$work = Join-Path $proof 'work'
$folder = Join-Path $work 'Components/Pages'
$log = Join-Path $proof 'transcript.txt'
New-Item -ItemType Directory -Path $proof -Force | Out-Null
Write-Output "Evidence $proof"
@($identity; $hashes; $files.Keys) | Set-Content -LiteralPath $log
function Invoke-CompilerStep([string[]]$Arguments, [string]$Label) {
    $outputFile = Join-Path $proof "$Label.log"
    "dotnet $Arguments" | Add-Content -LiteralPath $log
    & dotnet @Arguments *> $outputFile
    $code = $LASTEXITCODE
    "$Label exit=$code" | Add-Content -LiteralPath $log
    if ($Label -eq 'reject') {
        $diagnostics = Get-Content -LiteralPath $outputFile -Raw
        if ($code -eq 0 -or $diagnostics -notmatch 'Invalid\.cs\(6,\d+\): error CS(0411|1503)' -or
            $diagnostics -notmatch 'Invalid\.cs\(7,\d+\): error CS(0029|0266)' -or
            $diagnostics -notmatch 'Invalid\.cs\(8,\d+\): error CS(0411|1503)' -or
            $diagnostics -match '(?m)^(?!.*Invalid\.cs\([678],).*: error ') {
            throw "Expected errors on all three invalid calls. See $outputFile"
        }
    } elseif ($code -ne 0) {
        Get-Content -LiteralPath $outputFile -Tail 20 | Out-Host
        throw "Failed $Label. See $outputFile"
    }
}

try {
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    Push-Location -LiteralPath $work
    try {
        @{ sdk = @{version=$sdk;rollForward='disable'} } | ConvertTo-Json | Set-Content global.json
        '<configuration><packageSources><clear /></packageSources></configuration>' | Set-Content NuGet.Config
        $reference = ''
        Copy-Item -LiteralPath "$PSScriptRoot/consumer.cs.txt" -Destination 'Program.cs'
        if ($Assembly) {
            $reference = '<Reference Include="FeralBool.BlazorQuery"><HintPath>' + [Security.SecurityElement]::Escape($Assembly) + '</HintPath></Reference>'
        } else {
            $stub = Get-Content -LiteralPath "$PSScriptRoot/surface.cs.txt" -Raw
            $registration = @(Get-Examples $api 'Registration') | Where-Object { $_.StartsWith('public static IServiceCollection') }
            $parts = $registration -split 'public sealed class BlazorQueryOptions'
            $stub = $stub.Replace('/* registration */', $parts[0].TrimEnd() + ' => throw new NotSupportedException();')
            $stub += [Environment]::NewLine + 'public sealed class BlazorQueryOptions' + $parts[1]
            $stub = $stub.Replace('/* client */', ($client -replace '(?m)\)(?=\r?$)|notnull(?=\r?$)', '$0;'))
            $reads = @(Get-Examples $api 'Observing a query')[0] -replace '^IQueryClient QueryClient \{ get; \}\s*',''
            $writes = @(Get-Examples $api 'Mutations')[0]
            foreach ($pair in @{observers=$reads;mutations=$writes}.GetEnumerator()) {
                $members = ($pair.Value -split '\r?\n\r?\n' | ForEach-Object { "protected $_ => throw new NotSupportedException();" }) -join [Environment]::NewLine
                $stub = $stub.Replace("/* $($pair.Key) */", $members)
            }
            $stub | Set-Content Surface.cs
            Copy-Item Surface.cs -Destination $proof
        }
        @"
<Project Sdk="Microsoft.NET.Sdk.Razor">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <RootNamespace>DirectoryApp</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App" />$reference</ItemGroup>
</Project>
"@ | Set-Content DirectoryApp.csproj
        @'
@using DirectoryApp
@using Microsoft.AspNetCore.Components
@using Microsoft.AspNetCore.Components.Web
@using Microsoft.AspNetCore.Components.Forms
'@ | Set-Content _Imports.razor
        foreach ($name in $files.Keys) {
            $body = $files[$name]
            $path = Join-Path $folder $name
            switch ($name) {
                'Fixed.razor' { $body = '@inject IUserApi Api' + [Environment]::NewLine + $body }
                'Register.cs' {
                    $body = $body.Replace('using FeralBool.BlazorQuery;', 'using FeralBool.BlazorQuery; static class Registration { public static void Register(Microsoft.AspNetCore.Builder.WebApplicationBuilder builder) {') + ' } }'
                }
                'DirectoryToolbar.razor' { $path = $name }
            }
            Set-Content -LiteralPath $path -Value $body
        }
        Invoke-CompilerStep @('restore','--configfile','NuGet.Config','--disable-build-servers') 'restore'
        $build = @('build','--no-restore','--disable-build-servers','--nologo','-c','Release')
        Invoke-CompilerStep $build 'compile'
        $dll = 'bin/Release/net10.0/DirectoryApp.dll'
        (Get-FileHash $dll).Hash | Add-Content -LiteralPath $log
        if ($Assembly) { Invoke-CompilerStep @($dll) 'cache' }
        @'
using FeralBool.BlazorQuery;
using DirectoryApp;
static class Invalid
{
    static void Check(IQueryClient client) {
        _ = client.GetData(UserQueries.Searches);
        string? name = client.GetData(UserQueries.ById(42));
        client.SetData(UserQueries.Searches, 1);
    }
}
'@ | Set-Content Invalid.cs
        Copy-Item Invalid.cs -Destination $proof
        Invoke-CompilerStep $build 'reject'
    } finally { Pop-Location }
} catch {
    "FAIL $_" | Add-Content -LiteralPath $log
    throw
} finally {
    $expected = Join-Path $root '.audit/verify'
    if ((Split-Path $proof -Parent) -ne $expected -or (Split-Path $proof -Leaf) -notmatch '^[a-f0-9]{32}$' -or
        (Split-Path $work -Parent) -ne $proof -or (Split-Path $work -Leaf) -ne 'work') { throw 'Unexpected scratch path.' }
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
    if (Test-Path -LiteralPath $work) { throw 'Scratch cleanup failed.' }
    'cleanup=ok' | Add-Content -LiteralPath $log
}
"PASS $mode verification. Browser lifecycle untested." | Tee-Object -FilePath $log -Append
