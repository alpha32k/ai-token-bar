#Requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$checks = 0
$root = Join-Path ([System.IO.Path]::GetTempPath()) ('AITokenBar.PackageTests.' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $root 'publish'
New-Item -ItemType Directory -Path (Join-Path $publish 'tr') | Out-Null

function Assert-Condition([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
    $script:checks++
}

function Assert-Rejected([scriptblock]$Action, [string]$Expected) {
    try { & $Action | Out-Null }
    catch {
        Assert-Condition ($_.Exception.Message -like $Expected) "Unexpected error: $($_.Exception.Message)"
        return
    }
    throw "Expected rejection matching '$Expected'."
}

try {
    $appHost = New-Object byte[] 128
    $appHost[0] = 0x4d
    $appHost[1] = 0x5a
    $appHost[0x3c] = 0x40
    $appHost[0x40] = 0x50
    $appHost[0x41] = 0x45
    $appHost[0x44] = 0x64
    $appHost[0x45] = 0x86
    [IO.File]::WriteAllBytes((Join-Path $publish 'AITokenBar.exe'), $appHost)
    foreach ($file in @('AITokenBar.dll', 'AITokenBar.deps.json', 'hostfxr.dll', 'hostpolicy.dll', 'coreclr.dll',
                        'PresentationFramework.dll', 'WindowsBase.dll', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt',
                        'tr/AITokenBar.resources.dll')) {
        Set-Content -LiteralPath (Join-Path $publish $file) -Value "fixture $file"
    }
    $runtimeConfig = Join-Path $publish 'AITokenBar.runtimeconfig.json'
    Set-Content -LiteralPath $runtimeConfig -Value '{"runtimeOptions":{"tfm":"net10.0","includedFrameworks":[{"name":"Microsoft.WindowsDesktop.App","version":"10.0.15"}]}}'
    $pack = Join-Path $PSScriptRoot 'New-Package.ps1'
    $good = Join-Path $root 'prepared installer'
    & $pack -PublishDirectory $publish -OutputDirectory $good -AppVersion '0.1.0-alpha.3' | Out-Null
    $entries = Get-Content -LiteralPath (Join-Path $good 'PayloadFiles.iss')
    $integrity = Get-Content -LiteralPath (Join-Path $good 'PayloadIntegrity.iss')
    Assert-Condition ($entries.Count -eq 12) 'Expected every fixture file in the payload.'
    Assert-Condition (($entries -join ' ') -like '*DestDir: "{app}\tr"*') 'Turkish assembly must retain its directory.'
    Assert-Condition (($integrity -join ' ') -like '*CheckInstalledFile*THIRD-PARTY-NOTICES.txt*') 'Expected uninstall integrity data.'
    Assert-Condition (-not (Test-Path -LiteralPath (Join-Path $good 'Setup.exe'))) 'Staging must leave the compiler idle.'
    Assert-Rejected { & $pack -PublishDirectory $publish -OutputDirectory $good -AppVersion '1.0.0' } '*new output directory*'

    $forbidden = Join-Path $publish 'settings.json'
    Set-Content -LiteralPath $forbidden -Value 'synthetic preferences'
    Assert-Rejected { & $pack -PublishDirectory $publish -OutputDirectory (Join-Path $root 'forbidden') -AppVersion '1.0.0' } '*Unexpected publish file*'
    Remove-Item -LiteralPath $forbidden

    $link = Join-Path $publish 'zz'
    New-Item -ItemType Junction -Path $link -Target (Join-Path $publish 'tr') | Out-Null
    Assert-Rejected { & $pack -PublishDirectory $publish -OutputDirectory (Join-Path $root 'linked') -AppVersion '1.0.0' } '*Reparse points*'
    [IO.Directory]::Delete($link)

    $appHost[0x44] = 0x4c
    $appHost[0x45] = 0x01
    [IO.File]::WriteAllBytes((Join-Path $publish 'AITokenBar.exe'), $appHost)
    Assert-Rejected { & $pack -PublishDirectory $publish -OutputDirectory (Join-Path $root 'x86') -AppVersion '1.0.0' } '*x64 PE executable*'
    $appHost[0x44] = 0x64
    $appHost[0x45] = 0x86
    [IO.File]::WriteAllBytes((Join-Path $publish 'AITokenBar.exe'), $appHost)

    Set-Content -LiteralPath $runtimeConfig -Value '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.WindowsDesktop.App","version":"10.0.15"}}}'
    Assert-Rejected { & $pack -PublishDirectory $publish -OutputDirectory (Join-Path $root 'dependent') -AppVersion '1.0.0' } '*self-contained .NET 10*'
    Write-Output "$checks/$checks installer packaging checks passed."
}
finally {
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    $resolved = [IO.Path]::GetFullPath($root)
    if ([IO.Path]::GetDirectoryName($resolved) -eq $tempRoot -and
        [IO.Path]::GetFileName($resolved) -match '^AITokenBar\.PackageTests\.[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
