# 浩辰 CAD 辅助工具插件（v2.1）- 双版本一键安装
# 功能：
#   1. 自动检测本机已安装的浩辰 CAD 版本（2024/R24 与 2027/R27，可同时支持）
#   2. 按版本安装对应运行时的 DLL 到固定目录：
#        浩辰 2024 -> install\GstarCadDrawingLibrary-net48.dll (.NET Framework 4.8)
#        浩辰 2027 -> install\GstarCadDrawingLibrary-net8.dll  (.NET 8)
#      （浩辰 2027 托管运行时已切换为 .NET 8，两个版本的插件程序集不通用）
#   3. 写入各版本浩辰官方预留的 gcad.lsp 扩展点（各自安装目录的 Support 下），
#      实现 CAD 启动时自动加载；启动后输入 DLTOOL 打开辅助工具面板
# 用法：双击 install.bat，或在 PowerShell 中执行 .\install.ps1

$ErrorActionPreference = 'Stop'

# ---- 配置 ----
$packageRoot = $PSScriptRoot
$installDir  = 'E:\软件开发\浩辰CAD图纸库插件\install'
$lspMarker   = 'GstarCadDrawingLibrary-AutoLoad'

$targets = @(
    @{ Version = '2024'; Reg = 'R24'; Dll = Join-Path $packageRoot 'net48\GstarCadDrawingLibrary.dll';  InstalledName = 'GstarCadDrawingLibrary-net48.dll' },
    @{ Version = '2027'; Reg = 'R27'; Dll = Join-Path $packageRoot 'net8\GstarCadDrawingLibrary.dll';   InstalledName = 'GstarCadDrawingLibrary-net8.dll' }
)

function Find-GcadDir {
    param([string]$RegKey, [string[]]$FallbackPaths)
    # 1) 注册表 LOCATION（HKLM / HKCU / WOW6432Node，含 zh-cn 子键）
    $bases = @(
        "HKLM:\SOFTWARE\GstarSoft\GstarCAD\$RegKey",
        "HKLM:\SOFTWARE\WOW6432Node\GstarSoft\GstarCAD\$RegKey",
        "HKCU:\Software\GstarSoft\GstarCAD\$RegKey"
    )
    foreach ($base in $bases) {
        foreach ($sub in @('', '\zh-cn', '\zh-CN')) {
            $p = $base + $sub
            if (Test-Path $p) {
                $loc = (Get-ItemProperty -Path $p -ErrorAction SilentlyContinue).LOCATION
                if ($loc -and (Test-Path (Join-Path $loc 'gcad.exe'))) { return $loc }
            }
        }
    }
    # 2) 常见安装路径
    foreach ($c in $FallbackPaths) {
        if (Test-Path (Join-Path $c 'gcad.exe')) { return $c }
    }
    return $null
}

function Update-GcadLsp {
    param([string]$GcadDir, [string]$DllPath)
    # 写入/更新该浩辰版本 Support\gcad.lsp 中的本插件自动加载项。
    # AutoLISP 字符串中反斜杠是转义符，统一用正斜杠路径（findfile/NETLOAD 均支持）。
    $supportDir = Join-Path $GcadDir 'Support'
    if (-not (Test-Path $supportDir)) { New-Item -ItemType Directory -Path $supportDir -Force | Out-Null }
    $gcadLsp = Join-Path $supportDir 'gcad.lsp'
    $lispPath = $DllPath.Replace('\', '/')
    $loadLine = '(if (findfile "' + $lispPath + '") (command "_NETLOAD" "' + $lispPath + '"))'

    if (Test-Path $gcadLsp) {
        # 已有本插件加载项（含旧版本命名）：先移除旧行再写入最新路径
        $lines = Get-Content $gcadLsp -Encoding UTF8 | Where-Object {
            $_ -notlike "*$lspMarker*" -and $_ -notlike "*GstarCadDrawingLibrary*"
        }
        Set-Content -Path $gcadLsp -Value $lines -Encoding UTF8
    }

    Add-Content -Path $gcadLsp -Value ('; === ' + $lspMarker + ' ===') -Encoding UTF8
    Add-Content -Path $gcadLsp -Value $loadLine -Encoding UTF8
    Add-Content -Path $gcadLsp -Value ('; === end ' + $lspMarker + ' ===') -Encoding UTF8
    return $gcadLsp
}

# ---- 安装 ----
New-Item -ItemType Directory -Path $installDir -Force | Out-Null

$installedAny = $false
foreach ($t in $targets) {
    Write-Host ''
    Write-Host "---- 浩辰 CAD $($t.Version) ----"
    if (-not (Test-Path -LiteralPath $t.Dll)) {
        Write-Host "安装包中缺少 $($t.Dll)，跳过（本包未含该版本组件）。" -ForegroundColor Yellow
        continue
    }
    $gcadDir = Find-GcadDir -RegKey $t.Reg -FallbackPaths @(
        "D:\工作软件\浩辰CAD\浩辰CAD $($t.Version)",
        "D:\工作软件\浩辰CAD $($t.Version)",
        "C:\Program Files\GstarSoft\GstarCAD $($t.Version)"
    )
    if (-not $gcadDir) {
        Write-Host "未检测到浩辰 CAD $($t.Version)，跳过。" -ForegroundColor Yellow
        continue
    }
    Write-Host "检测到浩辰 CAD $($t.Version)：$gcadDir"

    $installedDll = Join-Path $installDir $t.InstalledName
    Copy-Item -LiteralPath $t.Dll -Destination $installedDll -Force
    # 同步安装同目录下的依赖程序集（如 net8 的 System.Text.Encoding.CodePages.dll）
    $depDir = Split-Path -Parent $t.Dll
    Get-ChildItem -LiteralPath $depDir -Filter *.dll | Where-Object { $_.Name -ne (Split-Path -Leaf $t.Dll) } | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $installDir $_.Name) -Force
        Write-Host "依赖已安装：$($_.Name)"
    }
    Write-Host "DLL 已安装到：$installedDll"

    $lspFile = Update-GcadLsp -GcadDir $gcadDir -DllPath $installedDll
    Write-Host "自动加载已写入：$lspFile"
    $installedAny = $true
}

# ---- 旧版残留提示 ----
$legacyDll = Join-Path $installDir 'GstarCadDrawingLibrary.dll'
if (Test-Path -LiteralPath $legacyDll) {
    Write-Host ''
    Write-Host "提示：发现旧版 DLL $legacyDll（v2.0 及之前）。v2.1 起改用 -net48 / -net8 命名，旧文件已不再被新安装引用，可在卸载时一并删除。" -ForegroundColor DarkGray
}

Write-Host ''
if ($installedAny) {
    Write-Host '安装完成！下次启动浩辰 CAD 时插件将自动加载（命令行提示"辅助工具已加载"）。' -ForegroundColor Green
    Write-Host '打开面板：输入 DLTOOL。卸载自动加载：双击 uninstall.bat。'
} else {
    Write-Host '没有检测到任何可安装的浩辰 CAD 版本。' -ForegroundColor Red
    Write-Host '可手动 NETLOAD 安装：启动浩辰 CAD -> 输入 NETLOAD -> 选择 net8\GstarCadDrawingLibrary.dll（2027）或 net48\GstarCadDrawingLibrary.dll（2024）。'
    exit 1
}
