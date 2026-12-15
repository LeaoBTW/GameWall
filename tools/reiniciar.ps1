# Fecha o GameWall, recompila e abre de novo (para testar mudanças).
$root = Split-Path $PSScriptRoot -Parent
Stop-Process -Name GameWall, MuralDeJogos -ErrorAction SilentlyContinue
Start-Sleep -Seconds 3
dotnet build "$root\GameWall.csproj" -c Release -v quiet -nologo | Select-String -Pattern " error |Compila|Build succeeded" | Select-Object -Unique
Remove-Item "$env:LOCALAPPDATA\GameWall\registro.txt" -ErrorAction SilentlyContinue
& "$root\bin\Release\net8.0-windows\GameWall.exe" @args
Write-Host "GameWall aberto. Deixe esta aba aberta."
