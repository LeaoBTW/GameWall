# Fecha o Mural de Jogos, recompila e abre de novo (para testar mudanças).
$root = Split-Path $PSScriptRoot -Parent
Stop-Process -Name MuralDeJogos -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 800
dotnet build "$root\GameWall.csproj" -c Release -v quiet -nologo | Select-String -Pattern " error |Compila|Build succeeded" | Select-Object -Unique
Remove-Item "$env:LOCALAPPDATA\MuralDeJogos\registro.txt" -ErrorAction SilentlyContinue
& "$root\bin\Release\net8.0-windows\MuralDeJogos.exe" @args
Write-Host "Mural de Jogos aberto. Deixe esta aba aberta."
