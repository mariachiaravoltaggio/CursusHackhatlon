# Crea la versione di Cursus pronta da avviare, senza .NET SDK e senza Ollama:
# uno zip per sistema operativo in pubblicazione\. Dentro ci sono l'app, il runtime .NET, i dati e le risposte AI registrate.
#   .\pubblica.ps1                      tutti i sistemi
#   .\pubblica.ps1 -Sistemi win-x64     solo Windows
param([string[]]$Sistemi = @('win-x64', 'osx-arm64', 'osx-x64', 'linux-x64'))

$ErrorActionPreference = 'Stop'
$uscita = Join-Path $PSScriptRoot 'pubblicazione'
New-Item -ItemType Directory -Force $uscita | Out-Null

foreach ($sistema in $Sistemi) {
    $cartella = Join-Path $uscita "Cursus-$sistema"
    if (Test-Path $cartella) { Remove-Item -Recurse -Force $cartella }
    dotnet publish (Join-Path $PSScriptRoot 'CursusVerify.csproj') -c Release -r $sistema --self-contained true `
        -p:PublishSingleFile=true -p:DebugType=none -o $cartella
    if ($LASTEXITCODE -ne 0) { throw "Pubblicazione non riuscita per $sistema" }

    $zip = "$cartella.zip"
    if (Test-Path $zip) { Remove-Item -Force $zip }
    Compress-Archive -Path (Join-Path $cartella '*') -DestinationPath $zip
    Write-Host "Pronto: $zip"
}
