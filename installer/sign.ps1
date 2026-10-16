# Подписывает файлы сертификатом из переменных окружения SIGN_PFX_BASE64 и SIGN_PFX_PASSWORD (секреты GitHub Actions).
# Вызывается из CI. Локально: задайте обе переменные и передайте пути файлов.
param([Parameter(Mandatory = $true)][string[]]$Files)

$ErrorActionPreference = 'Stop'
if (-not $env:SIGN_PFX_BASE64) { Write-Host 'Сертификат не задан, подпись пропущена'; exit 0 }

$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe |
    Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $signtool) { throw 'signtool.exe не найден' }

$pfx = Join-Path ([IO.Path]::GetTempPath()) 'deckpanel-sign.pfx'
[IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:SIGN_PFX_BASE64))
try {
    foreach ($file in $Files) {
        & $signtool.FullName sign /fd SHA256 /f $pfx /p $env:SIGN_PFX_PASSWORD /tr http://timestamp.digicert.com /td SHA256 /d 'DeckPanel' $file
        if ($LASTEXITCODE -ne 0) { throw "Не удалось подписать $file" }
        Write-Host "Подписан: $file"
    }
}
finally {
    Remove-Item $pfx -Force -ErrorAction SilentlyContinue
}
