#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$files = git -C $root -c core.quotepath=false ls-files --cached --others --exclude-standard -- 'src/*.cs' 'samples/*.cs' 'tests/*.cs' |
    Where-Object { Test-Path -LiteralPath (Join-Path $root $_) -PathType Leaf }
if ($LASTEXITCODE -or !$files) { throw 'Could not enumerate authored C# files.' }

$violations = foreach ($file in $files) {
    $source = [IO.File]::ReadAllText((Join-Path $root $file))
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source)
    $lines = $source -split '\r?\n'
    foreach ($node in $tree.GetRoot().DescendantNodes()) {
        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.LambdaExpressionSyntax] -and $node.Block) {
            $arrow = $node.ArrowToken.GetLocation().GetLineSpan().StartLinePosition
            $open = $node.Block.OpenBraceToken.GetLocation().GetLineSpan().StartLinePosition
            $close = $node.Block.CloseBraceToken.GetLocation().GetLineSpan().StartLinePosition
            if ($open.Line -eq $close.Line) { continue }

            $line = $lines[$arrow.Line]
            $indent = $line.Length - $line.TrimStart().Length
            if ($open.Character -ne $indent -or $close.Character -ne $indent) {
                "$file($($open.Line + 1)): Align both lambda braces with the line containing the arrow."
            }
        }

        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax] -or
            $node -is [Microsoft.CodeAnalysis.CSharp.Syntax.LocalFunctionStatementSyntax]) {
            $type = $node.ReturnType
            if ($type -is [Microsoft.CodeAnalysis.CSharp.Syntax.NullableTypeSyntax]) {
                $type = $type.ElementType
            }
            if ($type -is [Microsoft.CodeAnalysis.CSharp.Syntax.QualifiedNameSyntax]) {
                $namespace = $type.Left.DescendantTokens().ValueText -join ''
                if ($namespace -cnotin 'System.Threading.Tasks', 'global::System.Threading.Tasks') { continue }
                $type = $type.Right
            }
            if ($type -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.SimpleNameSyntax] -or
                $type.Arity -gt 1 -or $type.Identifier.ValueText -cnotin 'Task', 'ValueTask' -or
                $node.Identifier.ValueText.EndsWith('Async', [StringComparison]::Ordinal) -or
                $node.Modifiers.Text -contains 'override' -or $node.ExplicitInterfaceSpecifier -or
                $node.AttributeLists.Attributes.Name -match '^(Xunit\.)?(Fact|Theory)(Attribute)?$') { continue }

            $line = $node.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1
            "$file($line): Add the Async suffix to $($node.Identifier.ValueText)."
        }
    }
}
if ($violations) {
    $violations | Write-Output
    throw "Found $($violations.Count) convention violations."
}

$work = New-Item -ItemType Directory "$root/.audit/conventions/$([IO.Path]::GetRandomFileName())"
Copy-Item "$root/.editorconfig","$root/Directory.Build.props" -Destination $work
$project = New-Item -ItemType Directory "$work/tests/Client"
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>' |
    Set-Content "$project/Rules.csproj"
@'
public class ExampleTests
{
    public void A_behavior_name_is_allowed()
    {
    }

    private bool badHelper(int id, string message) => message.StartsWith(id.ToString());
}
'@ | Set-Content "$project/ExampleTests.cs"

$PSNativeCommandUseErrorActionPreference = $false
dotnet build $project.FullName -warnaserror -p:ErrorLog=rules.sarif *> "$work/build.log"
if (!$LASTEXITCODE) { throw 'The build accepted the invalid test helper.' }
$report = Get-Content "$project/rules.sarif" -Raw | ConvertFrom-Json
$actual = foreach ($result in $report.runs[0].results) {
    if ($result.level -in 'warning', 'error') {
        "$($result.ruleId) $($result.locations[0].resultFile.region.startLine)"
    }
}
if (Compare-Object @('IDE1006 7', 'CA1305 7', 'CA1310 7') @($actual)) {
    Get-Content "$work/build.log" | Out-Host
    throw 'Expected only the helper name, number formatting and prefix comparison diagnostics.'
}
Write-Output "Checked $($files.Count) C# files and verified the test project diagnostics."
