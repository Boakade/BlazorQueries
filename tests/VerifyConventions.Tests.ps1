#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = New-Item -ItemType Directory "$PSScriptRoot/../.audit/conventions/$([IO.Path]::GetRandomFileName())"
$tests = New-Item -ItemType Directory "$repo/tests"
Copy-Item "$PSScriptRoot/VerifyConventions.ps1" -Destination $tests
git -C $repo.FullName init --quiet

function Assert-AsyncDiagnostics([string]$case, [string[]]$expected) {
    $PSNativeCommandUseErrorActionPreference = $false
    $output = pwsh -NoProfile -File "$tests/VerifyConventions.ps1" 2>&1
    $exitCode = $LASTEXITCODE
    $actual = @($output | Where-Object { $_ -match '^tests/.*\.cs\(\d+\):' })
    if (!$exitCode -or (Compare-Object $expected $actual)) {
        $output | Out-Host
        throw "$case expected $($expected -join ', ')"
    }
    Write-Output "PASS $case"
}

@'
using System.Threading.Tasks;

class Example
{
    public Task Load() => Task.CompletedTask;
}
'@ | Set-Content "$tests/Original.cs"
'class Removed { }' | Set-Content "$tests/Removed.cs"
git -C $repo.FullName -c core.autocrlf=false add -- tests/Original.cs tests/Removed.cs
Rename-Item -LiteralPath "$tests/Original.cs" -NewName Example.cs
Rename-Item -LiteralPath "$tests/Removed.cs" -NewName Removed.txt
Assert-AsyncDiagnostics 'Unstaged moves' @(
    'tests/Example.cs(5): Add the Async suffix to Load.'
)

@'
using System.Threading.Tasks;

class Example
{
    public Task[] Collect() => [];
    public Task<int>[] CollectResults() => [];
    public global::System.Threading.Tasks.Task Work() => Task.CompletedTask;
    public System.Threading.Tasks.ValueTask<int> Read() => default;
    public Task SaveAsync() => Task.CompletedTask;
    public void Run()
    {
        global::System.Threading.Tasks.ValueTask Write() => default;
    }

    public Task<int[]> LoadRows() => Task.FromResult<int[]>([]);
    public Task? TryLoad() => null;
    public ValueTask[] CollectWrites() => [];
    public Other.Task Schedule() => new();
}

namespace Other
{
    public class Task { }
}
'@ | Set-Content "$tests/Example.cs"
Assert-AsyncDiagnostics 'Task return types' @(
    'tests/Example.cs(7): Add the Async suffix to Work.'
    'tests/Example.cs(8): Add the Async suffix to Read.'
    'tests/Example.cs(12): Add the Async suffix to Write.'
    'tests/Example.cs(15): Add the Async suffix to LoadRows.'
    'tests/Example.cs(16): Add the Async suffix to TryLoad.'
)
