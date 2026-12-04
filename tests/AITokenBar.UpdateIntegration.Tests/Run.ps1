param(
    [Parameter(Mandatory = $true)]
    [string]$DotNet
)

$ErrorActionPreference = 'Stop'
$dotnetPath = (Resolve-Path -LiteralPath $DotNet).Path
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$artifacts = Join-Path $repo 'artifacts'
$output = Join-Path $artifacts 'update-process-proof'
$fixtures = Join-Path $output 'fixtures'
[void][System.IO.Directory]::CreateDirectory($fixtures)
$testEnvironment = @{
    DOTNET_CLI_HOME = (Join-Path $output 'cli-home')
    DOTNET_NOLOGO = 'true'
    DOTNET_CLI_TELEMETRY_OPTOUT = 'true'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
}
$previousEnvironment = @{}
foreach ($variable in $testEnvironment.Keys) {
    $previousEnvironment[$variable] = [Environment]::GetEnvironmentVariable($variable, 'Process')
    [Environment]::SetEnvironmentVariable($variable, $testEnvironment[$variable], 'Process')
}

Push-Location -LiteralPath $repo
try {
    foreach ($version in '1.0.0', '2.0.0', '3.0.0', '4.0.0') {
        $publish = Join-Path $output "published-$version"
        $build = Join-Path $output "build-$version"
        $publishArguments = @(
            'publish', 'tests/AITokenBar.UpdateFixture/AITokenBar.UpdateFixture.csproj', '-c', 'Release',
            '-r', 'win-x64', '--self-contained', 'false', '-p:PublishSingleFile=true',
            '-p:EnableSingleFileAnalyzer=false', '-p:NuGetAudit=false', "-p:Version=$version",
            '--artifacts-path', $build, '-o', $publish, '--source', $artifacts
        )
        & $dotnetPath @publishArguments
        if ($LASTEXITCODE -ne 0) { throw "Update fixture $version failed with exit code $LASTEXITCODE." }

        $publishedExecutable = Join-Path $publish 'AITokenBar.UpdateFixture.exe'
        $namedFixture = Join-Path $fixtures "AITokenBar.UpdateFixture.$version.exe"
        Copy-Item -LiteralPath $publishedExecutable -Destination $namedFixture
    }

    $runArguments = @(
        'run', '--project', 'tests/AITokenBar.UpdateIntegration.Tests/AITokenBar.UpdateIntegration.Tests.csproj',
        '-c', 'Release', '--artifacts-path', (Join-Path $output 'integration'),
        "-p:UpdateFixtureDirectory=$fixtures", "-p:RestoreSources=$artifacts", '-p:NuGetAudit=false'
    )
    & $dotnetPath @runArguments
    if ($LASTEXITCODE -ne 0) { throw "Update process proof failed with exit code $LASTEXITCODE." }
}
finally {
    Pop-Location
    foreach ($variable in $previousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($variable, $previousEnvironment[$variable], 'Process')
    }
}
