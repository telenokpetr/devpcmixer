# Run as Administrator once, from this portable receiver directory.
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'FrodoMicReceiver.exe')).Path
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]::new($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Открой PowerShell от имени администратора и запусти этот файл. Нужно разрешить только локальный порт приёмника.'
}
$name = 'FrodoMicTest-4781-Private'
$existing = Get-NetFirewallRule -Name $name -ErrorAction SilentlyContinue
if ($existing) { Remove-NetFirewallRule -Name $name }
New-NetFirewallRule -Name $name -DisplayName 'Frodo Mic Test — домашняя сеть' -Direction Inbound -Action Allow -Profile Private -RemoteAddress LocalSubnet -Protocol TCP -LocalPort 4781 -Program $exe | Out-Null
Write-Host 'Готово: приёмник разрешён только в частной локальной сети, TCP 4781.'
