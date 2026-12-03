#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?\z')][string]$AppVersion,
    [string]$CompilerPath
)

$ErrorActionPreference = 'Stop'

function Assert-OrdinaryPath([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    while ($null -ne $item) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Reparse points cannot be used for packaging: $($item.FullName)"
        }
        $item = if ($item -is [IO.FileInfo]) { $item.Directory } else { $item.Parent }
    }
}

function Test-X64Executable([string]$Path) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        if ($reader.BaseStream.Length -lt 70 -or $reader.ReadUInt16() -ne 0x5a4d) { return $false }
        $reader.BaseStream.Position = 0x3c
        $header = $reader.ReadInt32()
        if ($header -lt 0x40 -or $header -gt $reader.BaseStream.Length - 6) { return $false }
        $reader.BaseStream.Position = $header
        return $reader.ReadUInt32() -eq 0x4550 -and $reader.ReadUInt16() -eq 0x8664
    }
    finally {
        $reader.Dispose()
    }
}

$publish = Get-Item -LiteralPath $PublishDirectory -Force
if ($publish -isnot [IO.DirectoryInfo]) { throw 'PublishDirectory must be a directory.' }
Assert-OrdinaryPath $publish.FullName
$destination = [IO.Path]::GetFullPath($OutputDirectory, (Get-Location).Path).TrimEnd('\')
if (Test-Path -LiteralPath $destination) { throw 'Specify a new output directory for each package.' }
$destinationParent = [IO.Path]::GetDirectoryName($destination)
if (!(Test-Path -LiteralPath $destinationParent -PathType Container)) { throw 'The output directory parent must already exist.' }
Assert-OrdinaryPath $destinationParent
if ($destination.StartsWith($publish.FullName.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The output directory must be outside the publish directory.'
}

$required = @('AITokenBar.exe', 'AITokenBar.dll', 'AITokenBar.deps.json', 'AITokenBar.runtimeconfig.json',
              'hostfxr.dll', 'hostpolicy.dll', 'coreclr.dll', 'PresentationFramework.dll', 'WindowsBase.dll',
              'tr\AITokenBar.resources.dll', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt')
$payload = [Collections.Generic.List[string]]::new()
$directories = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
$directories.Push($publish)
while ($directories.Count -gt 0) {
    foreach ($item in $directories.Pop().EnumerateFileSystemInfos()) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Reparse points cannot be packaged: $($item.FullName)"
        }
        $relative = [IO.Path]::GetRelativePath($publish.FullName, $item.FullName)
        if ($item -is [IO.DirectoryInfo]) {
            if ($relative -cnotmatch '\A[a-z]{2,3}(?:-[A-Za-z0-9]{2,8}){0,2}\z') {
                throw "Unexpected publish directory: $relative"
            }
            $directories.Push($item)
            continue
        }
        if ($relative -in $required -or
            $relative -cmatch '\A[A-Za-z0-9_.-]+\.dll\z' -or
            $relative -cmatch '\A[a-z]{2,3}(?:-[A-Za-z0-9]{2,8}){0,2}\\[A-Za-z0-9_.-]+\.resources\.dll\z' -or
            $relative -eq 'createdump.exe') {
            $payload.Add($relative)
        }
        elseif ($relative -cnotmatch '\A[A-Za-z0-9_.-]+\.pdb\z') {
            throw "Unexpected publish file: $relative"
        }
    }
}

foreach ($file in $required) {
    if ($file -notin $payload) { throw "Required publish file is missing: $file" }
}
if (!(Test-X64Executable (Join-Path $publish.FullName 'AITokenBar.exe'))) {
    throw 'AITokenBar.exe must be an x64 PE executable.'
}
$runtime = (Get-Content -LiteralPath (Join-Path $publish.FullName 'AITokenBar.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions
$desktop = $runtime.includedFrameworks | Where-Object { $_.name -eq 'Microsoft.WindowsDesktop.App' -and $_.version -match '\A10\.0\.[0-9]+\z' }
if ($runtime.tfm -ne 'net10.0' -or !$desktop) { throw 'The package requires a self-contained .NET 10 WPF publish.' }

$compiler = $null
if ($CompilerPath) {
    $compiler = Get-Item -LiteralPath $CompilerPath -Force
    Assert-OrdinaryPath $compiler.FullName
    $signature = Get-AuthenticodeSignature -LiteralPath $compiler.FullName
    $publisher = $signature.SignerCertificate?.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
    if ($compiler.Name -ne 'ISCC.exe' -or !(Test-X64Executable $compiler.FullName) -or
        $signature.Status -ne 'Valid' -or $publisher -ne 'Pyrsys B.V.') {
        throw 'Specify the verified Inno Setup 7.1.1 x64 ISCC.exe.'
    }
    $engineVersion = & $compiler.FullName '--version'
    if ($LASTEXITCODE -ne 0 -or ($engineVersion -join '').Trim() -ne '7.1.1') {
        throw 'The compiler engine must report version 7.1.1.'
    }
}

New-Item -ItemType Directory -Path $destination | Out-Null
$scriptSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'AITokenBar.iss') -Raw
Set-Content -LiteralPath (Join-Path $destination 'AITokenBar.iss') -Value $scriptSource -Encoding utf8BOM
$files = [Collections.Generic.List[string]]::new()
$integrity = [Collections.Generic.List[string]]::new()
$payload.Sort([StringComparer]::Ordinal)
foreach ($file in $payload) {
    $relativeDirectory = [IO.Path]::GetDirectoryName($file)
    $target = if ($relativeDirectory) { "{app}\$relativeDirectory" } else { '{app}' }
    $copy = Join-Path $destination "payload\$file"
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy)) | Out-Null
    [IO.File]::Copy((Join-Path $publish.FullName $file), $copy, $false)
    $hash = (Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash
    $files.Add(('Source: "payload\{0}"; DestDir: "{1}"; Flags: onlyifdoesntexist' -f $file, $target))
    $integrity.Add("  if not CheckInstalledFile(Root + '\$file', '$hash') then Exit;")
}
Set-Content -LiteralPath (Join-Path $destination 'PackageVersion.iss') -Value ('#define PackageVersion "{0}"' -f $AppVersion) -Encoding utf8BOM
Set-Content -LiteralPath (Join-Path $destination 'PayloadFiles.iss') -Value $files -Encoding ascii
Set-Content -LiteralPath (Join-Path $destination 'PayloadIntegrity.iss') -Value $integrity -Encoding ascii

if ($compiler) {
    # The generated setup program is never executed here.
    & $compiler.FullName (Join-Path $destination 'AITokenBar.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation exited with code $LASTEXITCODE." }
    if (!(Test-Path -LiteralPath (Join-Path $destination 'Setup.exe') -PathType Leaf)) {
        throw 'Inno Setup completed without writing the expected Setup.exe.'
    }
}
Write-Output $destination
