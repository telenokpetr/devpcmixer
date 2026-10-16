# Доверяет подписи DeckPanel на этом ПК, чтобы Windows не показывала «неизвестный издатель».
# Запускать один раз от администратора (правый клик → «Запустить с PowerShell от имени администратора»).
# Сертификат самоподписанный: он убирает предупреждение только на тех ПК, где вы его добавили.
$cer = Join-Path $PSScriptRoot 'DeckPanel-Signing.cer'
if (-not (Test-Path $cer)) { throw "Не найден файл $cer" }
Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPublisher | Out-Null
Write-Host 'Готово: подпись DeckPanel теперь считается доверенной на этом ПК.'
