$ErrorActionPreference = 'Stop'

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifactRoot = [System.IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts'))
$publishRoot = [System.IO.Path]::GetFullPath((Join-Path $artifactRoot 'siteasp-publish'))

if ([System.IO.Path]::GetDirectoryName($publishRoot) -ne $artifactRoot -or
    [System.IO.Path]::GetFileName($publishRoot) -ne 'siteasp-publish') {
    throw 'Unexpected publish directory.'
}

if (Test-Path -LiteralPath $publishRoot) {
    Remove-Item -LiteralPath $publishRoot -Recurse -Force
}

dotnet publish (Join-Path $projectRoot 'Backyard_Mech.csproj') --configuration Release --output $publishRoot
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$unexpected = @('appsettings.Local.json', 'appsettings.Development.json', 'tests', 'publish') |
    Where-Object { Test-Path -LiteralPath (Join-Path $publishRoot $_) }
if ($unexpected.Count -gt 0) {
    throw "Unexpected files in publish output: $($unexpected -join ', ')"
}

Write-Host "Ready for SFTP upload: $publishRoot"
