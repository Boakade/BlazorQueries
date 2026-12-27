param([string]$Feed, [string]$Version)
$ErrorActionPreference = 'Stop'
$base = "FeralBool.BlazorQuery.$Version"
$lib = 'lib/net10.0/FeralBool.BlazorQuery'

function Read-Entry($archive, $name) {
    $entry = $archive.GetEntry($name)
    if (!$entry -or !$entry.Length) { throw "Missing or empty $name" }
    $stream = $entry.Open()
    $copy = [IO.MemoryStream]::new()
    try { $stream.CopyTo($copy) } finally { $stream.Dispose() }
    $copy.Position = 0
    return $copy
}

function Assert-Contents($archive, $expected) {
    $actual = $archive.Entries.FullName | Where-Object {
        $_ -notin '_rels/.rels','[Content_Types].xml','FeralBool.BlazorQuery.nuspec' -and
            $_ -notmatch '^package/services/metadata/core-properties/[^/]+\.psmdcp$'
    }
    if (Compare-Object $expected @($actual) -CaseSensitive) { throw "Unexpected archive contents $actual" }
}

$package = [IO.Compression.ZipFile]::OpenRead("$Feed/$base.nupkg")
$symbols = [IO.Compression.ZipFile]::OpenRead("$Feed/$base.snupkg")
try {
    Assert-Contents $package @("$lib.dll","$lib.xml",'README.md','icon.png','LICENSE')
    Assert-Contents $symbols @("$lib.pdb")
    $xml = [xml]::new()
    $xml.Load((Read-Entry $package 'FeralBool.BlazorQuery.nuspec'))
    $meta = $xml.package.metadata
    if ($meta.authors -cne 'FeralBool' -or $meta.license.type -ne 'expression' -or
        $meta.license.InnerText -cne 'MIT' -or $meta.projectUrl -ne 'https://github.com/FeralBool/BlazorQuery') {
        throw 'Expected FeralBool as author, the MIT license and the public project URL'
    }
    if ($meta.id -cne 'FeralBool.BlazorQuery' -or $meta.version -ne $Version -or
        $meta.readme -ne 'README.md' -or $meta.icon -cne 'icon.png' -or !$meta.description -or !$meta.tags -or
        $meta.frameworkReferences -or $meta.frameworkAssemblies) { throw "Unexpected manifest $($meta.OuterXml)" }
    $group = $meta.dependencies.group
    $deps = $group.dependency | ForEach-Object { "$($_.id)@$($_.version)" }
    $expected = 'Microsoft.AspNetCore.Components@10.0.16','Microsoft.Extensions.DependencyInjection.Abstractions@10.0.16'
    if (@($group).Count -ne 1 -or $group.targetFramework -ne 'net10.0' -or (Compare-Object $expected $deps)) {
        throw "Unexpected dependencies $deps"
    }
    $xml.Save("$Feed/manifest.xml")
    foreach ($name in 'README.md','icon.png','LICENSE') { (Read-Entry $package $name).Dispose() }
    $xml.Load((Read-Entry $package "$lib.xml"))
    $members = $xml.doc.members.member
    $errorFlag = $members | Where-Object name -CEQ 'P:FeralBool.BlazorQuery.QueryResult`1.IsError'
    if ($errorFlag.summary -notmatch 'refresh' -or $errorFlag.summary -notmatch 'data') {
        throw 'IsError should explain data retained after a failed refresh.'
    }
    $prefetch = @($members | Where-Object name -Match '\.PrefetchAsync`')
    if ($prefetch.Count -ne 3 -or ($prefetch | Where-Object {
        $_.summary -notmatch 'service' -or $_.summary -notmatch 'caller cancellation'
    })) { throw 'Each prefetch overload must distinguish service failures from caller cancellation.' }
    $commit = git rev-parse HEAD
    if ($meta.repository.commit -cne $commit -or $meta.repository.url -cne $meta.projectUrl) {
        throw "Expected the repository and source revision $commit in the manifest."
    }

    $pe = [System.Reflection.PortableExecutable.PEReader]::new((Read-Entry $package "$lib.dll"))
    $provider = [System.Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream((Read-Entry $symbols "$lib.pdb"))
    try {
        $reader = $provider.GetMetadataReader()
        $codeView = $pe.ReadDebugDirectory() | Where-Object Type -eq CodeView
        $id = [System.Reflection.Metadata.BlobContentId]::new($reader.DebugMetadataHeader.Id)
        if ($pe.ReadCodeViewDebugDirectoryData($codeView).Guid -ne $id.Guid -or $codeView.Stamp -ne $id.Stamp) {
            throw 'Portable PDB does not match the distributed DLL'
        }
        $sourceLink = $null
        $embedded = foreach ($handle in $reader.CustomDebugInformation) {
            $info = $reader.GetCustomDebugInformation($handle)
            if ($reader.GetGuid($info.Kind) -eq [guid]'cc110556-a091-4d38-9fec-25ab9a351a6a') {
                $sourceLink = [Text.Encoding]::UTF8.GetString($reader.GetBlobBytes($info.Value)) | ConvertFrom-Json
            }
            if ($reader.GetGuid($info.Kind) -eq [guid]'0e8a571b-6926-466e-b4ad-8ab04611f5fe') { $info.Parent }
        }
        $expectedSource = "https://raw.githubusercontent.com/FeralBool/BlazorQuery/$commit/*"
        if ($sourceLink.documents.'/_/*' -cne $expectedSource) {
            throw "Source Link must map /_/* to $expectedSource. Found $($sourceLink | ConvertTo-Json)"
        }
        if (!$embedded -or $embedded.Count -ne $reader.Documents.Count) { throw 'Missing embedded sources' }
        foreach ($document in $reader.Documents) {
            $path = $reader.GetString($reader.GetDocument($document).Name)
            if ($path -notlike '/_/*') { throw "Unmapped source path in portable symbols $path" }
        }
        Write-Host "Verified $base, $deps, matching portable symbols and $($embedded.Count) embedded sources."
    } finally { $provider.Dispose(); $pe.Dispose() }
} finally { $symbols.Dispose(); $package.Dispose() }
