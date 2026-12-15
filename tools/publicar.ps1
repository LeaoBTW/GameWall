# Gera dist\MuralDeJogos.exe: um arquivo só, que roda sem instalar o .NET.
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "dist"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish "$root\GameWall.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $out -nologo -v quiet
Remove-Item "$out\*.xml" -ErrorAction SilentlyContinue
Get-ChildItem $out | Select-Object Name, @{ n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } }
