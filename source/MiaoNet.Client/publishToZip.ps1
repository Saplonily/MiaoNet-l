#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\MiaoNet.Launcher\MiaoNet.Launcher.csproj'
$archive = Join-Path $PSScriptRoot '..\artifacts\MiaoNet-WE.zip'
$stage = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$package = Join-Path $stage 'MiaoNet-WE'
try {
    dotnet publish $project -c Release -r win-x64 --self-contained false -p:UseCeleMiaoAuth=true -p:UseLocalhostPfx=false -p:DebugType=None -o $package
    if ($LASTEXITCODE -ne 0) { throw 'Launcher publish failed.' }
    foreach ($file in 'Celeste.exe', 'Celeste.dll', 'FNA.dll', '*.pfx') {
        if (Test-Path (Join-Path $package $file)) { throw "Unexpected package content: $file" }
    }
    Compress-Archive -Path $package -DestinationPath $archive -Force
    Get-Item $archive
} finally {
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
}