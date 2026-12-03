$ErrorActionPreference = 'SilentlyContinue'
Get-Process GenericPad | Stop-Process -Force
Remove-Item -LiteralPath (Join-Path ([Environment]::GetFolderPath('Desktop')) 'GenericPad.lnk') -Force
Remove-Item -LiteralPath (Join-Path ([Environment]::GetFolderPath('Programs')) 'GenericPad') -Recurse -Force
Remove-Item -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\GenericPad' -Recurse -Force
$target = $PSScriptRoot
Start-Process powershell.exe -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', "Start-Sleep -Seconds 2; Remove-Item -LiteralPath '$target' -Recurse -Force"
