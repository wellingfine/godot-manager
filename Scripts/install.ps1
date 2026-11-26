# Godot 版本管理器 —— 安装脚本（由自解压安装包调用，也可手动运行）
param(
    # 安装位置的「父目录」；不传则弹出文件夹选择对话框。
    # 首次安装会把程序装到 <父目录>\GodotManager 下，不会直接动到你选中的目录；
    # 已安装过时，对话框默认选中原安装目录，直接点「确定」即可原地升级。
    [string]$Target
)

$ErrorActionPreference = 'Stop'

$appName           = 'GodotManager'
$appTitle          = 'Godot 版本管理器'
$source            = Split-Path -Parent $MyInvocation.MyCommand.Path
$root              = Join-Path $env:LOCALAPPDATA $appName        # 用户配置所在（AppState.DataDirectory）
$installSubdir     = $appName                                    # 首次安装固定装到 <父目录>\GodotManager
$defaultParent     = Join-Path $env:LOCALAPPDATA 'Programs'      # 默认父目录，避免和上面的配置目录撞车
$startMenu         = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$desktop           = [Environment]::GetFolderPath('Desktop')
$uninstallKey      = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\' + $appName
$exeName           = $appName + '.exe'
$linkName          = $appTitle + '.lnk'
$uninstallLinkName = '卸载 ' + $appTitle + '.lnk'
$desktopLink       = Join-Path $desktop $linkName
$startLink         = Join-Path $startMenu $linkName
$uninstallLink     = Join-Path $startMenu $uninstallLinkName

Write-Host ''
Write-Host ('  ' + $appTitle + ' 安装程序')
Write-Host '  --------------------------'
Write-Host ''

# 0. 读取已有安装信息并确定安装位置
# 注册表里有卸载项就说明不是首次安装：升级时不再询问桌面快捷方式。
$reg = Get-ItemProperty -Path $uninstallKey -ErrorAction SilentlyContinue
$previousInstall = ''
if ($reg -and $reg.InstallLocation) {
    $previousInstall = $reg.InstallLocation.TrimEnd('\')
}
$isUpgrade = ($previousInstall -ne '')
if ($isUpgrade) {
    Write-Host ('  检测到已安装版本：' + $previousInstall)
}
$createDesktop = $true

if ([string]::IsNullOrWhiteSpace($Target)) {
    Add-Type -AssemblyName System.Windows.Forms

    # 已安装过就把对话框直接定位到原安装目录，避免升级时装到别处、留下两份程序。
    $selectedParent = $defaultParent
    if ($isUpgrade -and (Test-Path -LiteralPath $previousInstall)) {
        $selectedParent = $previousInstall
    }
    # 默认父目录可能还不存在，先建好，对话框才能正确预选
    if (-not (Test-Path -LiteralPath $selectedParent)) {
        New-Item -ItemType Directory -Path $selectedParent -Force | Out-Null
    }

    $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
    if ($isUpgrade) {
        $dialog.Description = '已安装到 ' + $previousInstall + '；直接点「确定」原地升级，或另选安装位置'
    } else {
        $dialog.Description = '选择 ' + $appTitle + ' 的安装位置（将在其下创建 ' + $installSubdir + ' 目录）'
    }
    $dialog.SelectedPath = $selectedParent
    $dialog.ShowNewFolderButton = $true
    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
        Write-Host '  已取消安装。'
        exit 10
    }
    $parent = $dialog.SelectedPath

    if ($isUpgrade) {
        # 升级沿用当前状态：桌面上有快捷方式就继续保留，没有就不再创建，也不弹窗询问。
        $createDesktop = (Test-Path -LiteralPath $desktopLink)
    } else {
        # 只有首次安装才询问是否创建桌面快捷方式
        $answer = [System.Windows.Forms.MessageBox]::Show(
            '是否创建桌面快捷方式？', $appTitle,
            [System.Windows.Forms.MessageBoxButtons]::YesNo,
            [System.Windows.Forms.MessageBoxIcon]::Question)
        $createDesktop = ($answer -eq [System.Windows.Forms.DialogResult]::Yes)
    }
} else {
    $parent = $Target
    if ($isUpgrade) {
        $createDesktop = (Test-Path -LiteralPath $desktopLink)
    }
}

# 目标目录：选中原安装目录（或任何已含主程序 / 名为 GodotManager 的目录）时原地安装，
# 否则在其下创建 GodotManager 子目录，避免升级时套出 GodotManager\GodotManager。
$selected = $parent.TrimEnd('\')
$inPlace = ($isUpgrade -and ($selected -eq $previousInstall)) -or
           ((Split-Path -Leaf $selected) -eq $installSubdir) -or
           (Test-Path -LiteralPath (Join-Path $parent $exeName))
if ($inPlace) {
    $target = $parent
} else {
    $target = Join-Path $parent $installSubdir
}
$exe = Join-Path $target $exeName
# 只要最终安装目录仍是原目录，就按「原地升级」处理（不删目录、不动快捷方式），
# 用户选到原目录的父目录时也算原地升级。
$upgradeInPlace = $isUpgrade -and ($target.TrimEnd('\') -eq $previousInstall)

# 版本号由打包脚本写进载荷
$version = '0.0.0'
$versionFile = Join-Path $source 'version.txt'
if (Test-Path -LiteralPath $versionFile) {
    $version = (Get-Content -LiteralPath $versionFile -First 1).Trim()
}

# 确保卸载脚本目录存在（原设计放在 LOCALAPPDATA\GodotManager）
if (-not (Test-Path -LiteralPath $root)) {
    New-Item -ItemType Directory -Path $root -Force | Out-Null
}

# 1. 复制程序文件
# 原地升级时绝不整目录删除：删掉 exe 后 Windows 会把「固定到开始菜单」的项一并移除，
# 之后重建同名快捷方式也留不住用户原来的固定项 / 自定义设置。
# 先结束正在运行的程序，避免 exe 被占用导致覆盖失败、留下指向不存在 exe 的快捷方式。
Get-Process -Name $appName -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

if ($source.TrimEnd('\') -ne $target.TrimEnd('\')) {
    if (-not $upgradeInPlace -and (Test-Path -LiteralPath $target)) {
        if ($target.TrimEnd('\') -eq $root.TrimEnd('\')) {
            throw ('不能清空用户配置目录：' + $root)
        }
        Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (-not (Test-Path -LiteralPath $target)) {
        New-Item -ItemType Directory -Path $target -Force | Out-Null
    }
    $skip = @('install.cmd', 'install.ps1', 'uninstall.ps1', 'version.txt')
    Get-ChildItem -LiteralPath $source -File |
        Where-Object { $skip -notcontains $_.Name } |
        ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $target $_.Name) -Force
        }
}
Write-Host ('  已安装到 ' + $target)

# 2. 卸载器（放在 root 下，卸载时保留用户配置）
Copy-Item -LiteralPath (Join-Path $source 'uninstall.ps1') -Destination (Join-Path $root 'uninstall.ps1') -Force
$uninstallCmd = Join-Path $root 'uninstall.cmd'
@('@echo off', 'powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1"', 'pause') -join "`r`n" |
    Set-Content -LiteralPath $uninstallCmd -Encoding ASCII

# 3. 快捷方式：只在缺失或目标路径变化时才写 .lnk；
#    已存在的一律不动，保留用户「固定到开始菜单」以及自定义过的快捷方式。
$shell = New-Object -ComObject WScript.Shell
function Ensure-Shortcut([string]$path, [string]$targetPath, [string]$workDir, [string]$icon) {
    if (Test-Path -LiteralPath $path) {
        try {
            $old = $shell.CreateShortcut($path)
            if ([string]::Equals($old.TargetPath, $targetPath, [System.StringComparison]::OrdinalIgnoreCase)) {
                return
            }
        } catch {
            # 读取失败（快捷方式损坏等）时按重建处理
        }
    }
    $link = $shell.CreateShortcut($path)
    $link.TargetPath = $targetPath
    $link.WorkingDirectory = $workDir
    $link.Description = $appTitle
    $link.IconLocation = $icon
    $link.Save()
}
# 开始菜单始终保证可用；桌面按首次安装的选择 / 升级时的现状
Ensure-Shortcut $startLink $exe $target ($exe + ',0')
if ($createDesktop) {
    Ensure-Shortcut $desktopLink $exe $target ($exe + ',0')
}
Ensure-Shortcut $uninstallLink $uninstallCmd $root $uninstallCmd

# 4. 注册到「应用和功能」
New-Item -Path $uninstallKey -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'DisplayName' -Value $appTitle -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'DisplayVersion' -Value $version -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'Publisher' -Value 'v0tx' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'InstallLocation' -Value $target -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'UninstallString' -Value ('"' + $uninstallCmd + '"') -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'DisplayIcon' -Value ($exe + ',0') -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'NoModify' -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'NoRepair' -Value 1 -PropertyType DWord -Force | Out-Null

if ($createDesktop) {
    Write-Host '  快捷方式已就绪：开始菜单 + 桌面'
} else {
    Write-Host '  快捷方式已就绪：开始菜单（未创建桌面快捷方式）'
}
Write-Host ''
Write-Host '  安装完成，正在启动...'
Write-Host ''
Start-Process -FilePath $exe
