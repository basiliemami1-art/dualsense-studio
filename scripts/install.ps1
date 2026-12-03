$ErrorActionPreference = 'Stop'
$source = $PSScriptRoot
$target = Join-Path $env:LOCALAPPDATA 'Programs\GenericPad'

$vigemService = Get-Service -Name 'ViGEmBus', 'Nefarius VirtualPad Driver Service' -ErrorAction SilentlyContinue
if (-not $vigemService) {
    Add-Type -AssemblyName PresentationFramework
    $message = "برای اینکه بازی‌ها دسته را به‌صورت XInput بشناسند، درایور امضاشده ViGEmBus لازم است.`n`nآیا اکنون نصب شود؟"
    $choice = [System.Windows.MessageBox]::Show($message, 'GenericPad — درایور سازگاری بازی', 'YesNo', 'Information')
    if ($choice -eq 'Yes') {
        $driverSetup = Join-Path $source 'ViGEmBus_1.22.0_x64_x86_arm64.exe'
        $driverProcess = Start-Process -FilePath $driverSetup -ArgumentList '/passive', '/norestart' -Verb RunAs -Wait -PassThru
        if ($driverProcess.ExitCode -notin 0, 3010) {
            [System.Windows.MessageBox]::Show("نصب درایور کامل نشد (کد $($driverProcess.ExitCode)). برنامه نصب می‌شود، اما خروجی XInput تا نصب درایور غیرفعال می‌ماند.", 'GenericPad', 'OK', 'Warning') | Out-Null
        }
    }
}

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $source 'GenericPad.exe') $target -Force
Copy-Item (Join-Path $source 'uninstall.ps1') $target -Force
Copy-Item (Join-Path $source 'THIRD-PARTY-NOTICES.md') $target -Force
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'GenericPad.lnk'))
$shortcut.TargetPath = Join-Path $target 'GenericPad.exe'
$shortcut.WorkingDirectory = $target
$shortcut.Save()
$startMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'GenericPad'
New-Item -ItemType Directory -Force $startMenuDir | Out-Null
$menuShortcut = $shell.CreateShortcut((Join-Path $startMenuDir 'GenericPad.lnk'))
$menuShortcut.TargetPath = Join-Path $target 'GenericPad.exe'
$menuShortcut.WorkingDirectory = $target
$menuShortcut.Save()
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\GenericPad'
New-Item -Path $uninstallKey -Force | Out-Null
Set-ItemProperty -Path $uninstallKey -Name DisplayName -Value 'GenericPad'
Set-ItemProperty -Path $uninstallKey -Name DisplayVersion -Value '1.0.0'
Set-ItemProperty -Path $uninstallKey -Name Publisher -Value 'GenericPad contributors'
Set-ItemProperty -Path $uninstallKey -Name InstallLocation -Value $target
Set-ItemProperty -Path $uninstallKey -Name UninstallString -Value "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $target 'uninstall.ps1')`""
Set-ItemProperty -Path $uninstallKey -Name NoModify -Type DWord -Value 1
Set-ItemProperty -Path $uninstallKey -Name NoRepair -Type DWord -Value 1
Start-Process (Join-Path $target 'GenericPad.exe')
