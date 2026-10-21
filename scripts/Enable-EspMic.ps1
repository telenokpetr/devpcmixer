# Включает консоль ESP32 и её микрофон в config.json агента DeckPanel.
# Запускать при закрытом агенте (меню трея -> «Выход»): работающий агент перезаписывает конфиг своим состоянием.
#   .\Enable-EspMic.ps1 -Port COM10
param(
    [string]$Port = 'COM10',
    [int]$Baud = 921600,
    [double]$GainDb = 6,
    [string]$OutputDevice = 'CABLE In',      # часть названия виртуального кабеля
    [string]$ConfigPath = "$env:APPDATA\DeckPanel\config.json",
    [switch]$StopAgent
)
$ErrorActionPreference = 'Stop'

if ($StopAgent) {
    Get-Process DeckPanel.Agent -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}
if (Get-Process DeckPanel.Agent -ErrorAction SilentlyContinue) {
    throw 'Агент DeckPanel запущен. Закройте его (трей -> Выход) и повторите.'
}
if (-not (Test-Path $ConfigPath)) { throw "Не найден $ConfigPath" }

# идентификатор устройства вывода (виртуальный кабель) берём у системы
$dll = Get-ChildItem "$env:ProgramFiles\DeckPanel", "$env:LOCALAPPDATA\Programs\DeckPanel", "$PSScriptRoot\..\dist\agent-*" -Filter NAudio.Wasapi.dll -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $dll) { throw 'Не найден NAudio.Wasapi.dll рядом с установленным агентом' }
Add-Type -Path (Join-Path $dll.DirectoryName 'NAudio.Core.dll')
Add-Type -Path $dll.FullName
$enum = New-Object NAudio.CoreAudioApi.MMDeviceEnumerator
$device = $enum.EnumerateAudioEndPoints([NAudio.CoreAudioApi.DataFlow]::Render, [NAudio.CoreAudioApi.DeviceState]::Active) |
    Where-Object { $_.FriendlyName -like "*$OutputDevice*" } | Select-Object -First 1
if (-not $device) { throw "Устройство вывода «$OutputDevice» не найдено" }

$backup = "$ConfigPath.bak-$(Get-Date -Format yyyyMMdd-HHmmss)"
Copy-Item $ConfigPath $backup
$config = Get-Content $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $config.hardware) { $config | Add-Member -NotePropertyName hardware -NotePropertyValue ([pscustomobject]@{}) }
$hw = $config.hardware
foreach ($pair in @{ enabled = $true; portName = $Port; baudRate = $Baud }.GetEnumerator()) {
    $hw | Add-Member -NotePropertyName $pair.Key -NotePropertyValue $pair.Value -Force
}
$hw | Add-Member -NotePropertyName mic -NotePropertyValue ([pscustomobject]@{ enabled = $true; outputDeviceId = $device.ID; gainDb = $GainDb }) -Force
$config | ConvertTo-Json -Depth 32 | Set-Content $ConfigPath -Encoding UTF8
Write-Host "Готово. Резервная копия: $backup"
Write-Host "Консоль: $Port, $Baud бод. Микрофон консоли -> $($device.FriendlyName)"
