<#
.SYNOPSIS
    Builds Conduit into artifacts\publish\<rid> and a zip next to it.

.DESCRIPTION
    Self-contained (.NET runtime and Windows App SDK included): the target computer needs only OpenVPN
    (2.6 or later, with its Interactive Service). Runs the unit tests first.

.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -Runtime all -SkipTests
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64', 'all')]
    [string] $Runtime = 'win-x64',
    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed with exit code $LASTEXITCODE." }
}

$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
if (-not $SkipTests) { Invoke-Dotnet test --project (Join-Path $root 'tests\Conduit.Core.Tests') -c Release -p:Platform=x64 }

foreach ($rid in $(if ($Runtime -eq 'all') { 'win-x64', 'win-arm64' } else { $Runtime })) {
    $platform = if ($rid -eq 'win-arm64') { 'ARM64' } else { 'x64' }
    $out = Join-Path $root "artifacts\publish\$rid"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    Write-Host "Publishing Conduit $version for $rid" -ForegroundColor Cyan
    Invoke-Dotnet publish (Join-Path $root 'src\Conduit.App\Conduit.App.csproj') -c Release -r $rid "-p:Platform=$platform" `
        --self-contained -p:PublishReadyToRun=true -p:DebugType=none -o $out

    $zip = Join-Path $root "artifacts\Conduit-$version-$rid.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path "$out\*" -DestinationPath $zip
    Write-Host "  $zip" -ForegroundColor Green
}
