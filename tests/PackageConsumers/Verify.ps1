#requires -Version 7.4
param([switch]$IncludeBaseline)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$version = '1.0.0'
$run = (New-Item -ItemType Directory "$root/.audit/package/$([IO.Path]::GetRandomFileName())").FullName
$feed = "$run/feed"
$config = "$run/NuGet.Config"
$previous = $env:NUGET_PACKAGES
Push-Location $root
try {
    Write-Host "Validation directory $run"
    if ((dotnet --version) -notmatch '^10\.') { throw '.NET 10 SDK required' }
    dotnet pack src/BlazorQueries -c Release -o $feed -p:ContinuousIntegrationBuild=true -warnaserror
    & "$PSScriptRoot/Inspect.ps1" -Feed $feed -Version $version
    $name = "BlazorQueries.$version.nupkg"
    $hash = (Get-FileHash "$feed/$name").Hash
    $symbols = "BlazorQueries.$version.snupkg"
    "$hash  $name", "$((Get-FileHash "$feed/$symbols").Hash)  $symbols" | Set-Content "$feed/sha256.txt"
    @'
<configuration>
  <packageSources>
    <clear />
    <add key="candidate" value="feed" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="candidate"><package pattern="BlazorQueries" /></packageSource>
    <packageSource key="nuget"><package pattern="*" /></packageSource>
  </packageSourceMapping>
  <fallbackPackageFolders><clear /></fallbackPackageFolders>
</configuration>
'@ | Set-Content $config

    foreach ($target in 'Server','Wasm') {
        foreach ($variant in 'Plain','Query','Scenarios') {
            $id = "$target-$variant"
            $dir = (New-Item -ItemType Directory "$run/$id").FullName
            $env:NUGET_PACKAGES = "$run/packages/$id"
            $plain = $variant -eq 'Plain'
            $page = $plain ? 'Plain' : 'Query'
            Copy-Item "$PSScriptRoot/Directory.Build.props" $dir
            foreach ($folder in $target,'Shared',$page) {
                Copy-Item "$PSScriptRoot/$folder/*" $dir -Recurse -Force
            }
            if ($variant -eq 'Scenarios') {
                Copy-Item "$PSScriptRoot/Scenarios" "$dir/Pages" -Recurse
            }
            $project = "$dir/$target.csproj"
            $props = @("-p:CandidateVersion=$version","-p:Plain=$plain",'-p:Configuration=Release','-p:ContinuousIntegrationBuild=true')
            dotnet restore $project --configfile $config @props -warnaserror
            $assets = Get-Content "$dir/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
            if ($assets.libraries.Values.type -contains 'project') { throw "Unexpected project reference in $id" }
            $dependency = $assets.libraries["BlazorQueries/$version"]
            $archive = "$env:NUGET_PACKAGES/blazorqueries/$version/$($name.ToLowerInvariant())"
            if ($plain) {
                if ($dependency -or (Test-Path $archive)) { throw "Control restored the library" }
            } elseif ($dependency.type -ne 'package' -or (Get-FileHash $archive).Hash -ne $hash) {
                throw "$id did not restore the packed candidate"
            }
            dotnet publish $project --no-restore @props -m:1 -warnaserror -o "$run/published/$id"
            if ($target -eq 'Wasm' -and !$plain) {
                $inputDll = Get-Item "$env:NUGET_PACKAGES/blazorqueries/$version/lib/net10.0/BlazorQueries.dll"
                $linked = Get-Item "$dir/obj/Release/net10.0/linked/BlazorQueries.dll"
                if ((Get-FileHash $linked).Hash -eq (Get-FileHash $inputDll).Hash) {
                    throw "The linker copied the library unchanged in $id"
                }
                Write-Host "$id managed library bytes before and after linking" $inputDll.Length $linked.Length
            }
        }
    }
    $env:NUGET_PACKAGES = "$run/packages/examples"
    & "$PSScriptRoot/Examples.ps1" -Root $root -Work "$run/examples" -Version $version -Config $config
    if ((Get-FileHash "$env:NUGET_PACKAGES/blazorqueries/$version/$($name.ToLowerInvariant())").Hash -ne $hash) {
        throw 'Examples restored different bytes'
    }
    if ($IncludeBaseline) {
        git archive --format=zip -o "$run/baseline.zip" v0.1.0 README.md docs
        Expand-Archive -LiteralPath "$run/baseline.zip" -DestinationPath "$run/baseline"
        $env:NUGET_PACKAGES = "$run/packages/legacy"
        & "$PSScriptRoot/Examples.ps1" -Root "$run/baseline" -Work "$run/legacy" -Version $version -Config $config -Baseline
        if ((Get-FileHash "$env:NUGET_PACKAGES/blazorqueries/$version/$($name.ToLowerInvariant())").Hash -ne $hash) {
            throw 'The v0.1.0 examples restored different bytes'
        }
    }
    node "$PSScriptRoot/browser.mjs" $run
    Write-Host "PASS $name SHA256 $hash"
} finally {
    $env:NUGET_PACKAGES = $previous
    Pop-Location
}
