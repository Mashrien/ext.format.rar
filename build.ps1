param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../MNX_Builds/ext.format.rar/win-x64')
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'ext.format.rar.csproj'
& dotnet publish $project -c Release -r win-x64 -o $OutputDirectory
if ($LASTEXITCODE -ne 0) {
    throw 'NativeAOT publish failed.'
    }
