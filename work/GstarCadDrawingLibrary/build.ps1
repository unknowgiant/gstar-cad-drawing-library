param(
    [string]$Configuration = "Release",
    [string]$GstarCadInstallDir = "",
    [string]$GstarCad2027InstallDir = "",
    [string]$DotNetSdkDir = ""
)

# 双目标构建：
#   1) net48      -> 浩辰 CAD 2024 (R24)，老式 csproj + Framework MSBuild
#   2) net8.0-win -> 浩辰 CAD 2027 (R27)，SDK-style csproj + .NET 8 SDK
# 浩辰 2027 托管运行时已切换为 .NET 8，2024 的 .NET Framework 4.8 程序集无法在其中
# 加载，因此同一份源码按两个目标分别编译。产物统一放入 package\。
# 本机若无 2024 安装目录，可跳过 net48（保留既有已验证的 net48 产物）。

$ErrorActionPreference = "Stop"
$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$frameworkProject = Join-Path $projectDir "GstarCadDrawingLibrary.csproj"
$net8Project = Join-Path $projectDir "GstarCadDrawingLibrary.Net8.csproj"
$packageDir = Join-Path $projectDir "package"
New-Item -ItemType Directory -Force -Path $packageDir | Out-Null

function Find-GcadDir {
    param(
        [string]$RegRoot,          # 例如 HKLM:\SOFTWARE\GstarSoft\GstarCAD\R27
        [string[]]$NamePatterns,   # 卸载注册表 DisplayName 匹配
        [string[]]$FallbackPaths
    )
    # 1) 注册表 LOCATION（HKLM / HKCU，含 zh-cn 子键）
    foreach ($base in @($RegRoot, ($RegRoot -replace ':\\SOFTWARE\\', ':\SOFTWARE\WOW6432Node\'))) {
        foreach ($sub in @('', '\zh-cn', '\zh-CN')) {
            $p = $base + $sub
            if (Test-Path $p) {
                $loc = (Get-ItemProperty -Path $p -ErrorAction SilentlyContinue).LOCATION
                if ($loc -and (Test-Path (Join-Path $loc 'gcad.exe'))) { return $loc }
            }
        }
    }
    # 2) HKCU 同名键
    $hkcuRoot = $RegRoot -replace '^HKLM:', 'HKCU:'
    foreach ($sub in @('', '\zh-cn', '\zh-CN')) {
        $p = $hkcuRoot + $sub
        if (Test-Path $p) {
            $loc = (Get-ItemProperty -Path $p -ErrorAction SilentlyContinue).LOCATION
            if ($loc -and (Test-Path (Join-Path $loc 'gcad.exe'))) { return $loc }
        }
    }
    # 3) 卸载注册表 DisplayName 匹配
    $uninstallKeys = @(
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*",
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*"
    )
    $installation = Get-ItemProperty $uninstallKeys -ErrorAction SilentlyContinue |
        Where-Object {
            $item = $_
            $item.DisplayName -and ($NamePatterns | Where-Object { $item.DisplayName -match $_ })
        } |
        Select-Object -First 1
    if ($installation -and $installation.InstallLocation -and
        (Test-Path (Join-Path $installation.InstallLocation 'gcad.exe'))) {
        return $installation.InstallLocation
    }
    # 4) 常见路径
    foreach ($c in $FallbackPaths) {
        if (Test-Path (Join-Path $c 'gcad.exe')) { return $c }
    }
    return $null
}

$built = @()

# ---------- 1) net48 / 浩辰 CAD 2024 ----------
$dir2024 = $null
if (-not [string]::IsNullOrWhiteSpace($GstarCadInstallDir)) {
    if (Test-Path (Join-Path $GstarCadInstallDir 'GcCoreMgd.dll')) { $dir2024 = $GstarCadInstallDir }
}
if (-not $dir2024) {
    $dir2024 = Find-GcadDir -RegRoot 'HKLM:\SOFTWARE\GstarSoft\GstarCAD\R24' `
        -NamePatterns @('CAD 2024') `
        -FallbackPaths @('D:\工作软件\浩辰CAD\浩辰CAD 2024', 'D:\工作软件\浩辰CAD 2024', 'C:\Program Files\GstarSoft\GstarCAD 2024')
}

$net48Dll = Join-Path $packageDir "net48\GstarCadDrawingLibrary.dll"
if ($dir2024) {
    Write-Host "=== [1/2] 构建 net48（浩辰 CAD 2024）：$dir2024"
    $msbuild = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
    if (-not (Test-Path -LiteralPath $msbuild)) { throw ".NET Framework MSBuild was not found." }
    & $msbuild $frameworkProject /t:Rebuild "/p:Configuration=$Configuration" "/p:Platform=x64" "/p:GstarCadInstallDir=$dir2024" /v:minimal /nologo
    if ($LASTEXITCODE -ne 0) { throw "net48 build failed with exit code $LASTEXITCODE." }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $net48Dll) | Out-Null
    Copy-Item -LiteralPath (Join-Path $projectDir "bin\$Configuration\GstarCadDrawingLibrary.dll") -Destination $net48Dll -Force
    $built += 'net48'
} else {
    Write-Host "=== [1/2] 未找到浩辰 CAD 2024 安装目录，跳过 net48 编译。" -ForegroundColor Yellow
    $existing = Join-Path $projectDir "bin\$Configuration\GstarCadDrawingLibrary.dll"
    if (Test-Path -LiteralPath $existing) {
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $net48Dll) | Out-Null
        Copy-Item -LiteralPath $existing -Destination $net48Dll -Force
        Write-Host "    复用既有已验证的 net48 产物：$existing" -ForegroundColor Yellow
        $built += 'net48(复用)'
    } else {
        Write-Host "    且无既有 net48 产物，package\net48 将缺失（不影响 2027 版）。" -ForegroundColor Yellow
    }
}

# ---------- 2) net8.0 / 浩辰 CAD 2027 ----------
$dir2027 = $null
if (-not [string]::IsNullOrWhiteSpace($GstarCad2027InstallDir)) {
    if (Test-Path (Join-Path $GstarCad2027InstallDir 'GcCoreMgd.dll')) { $dir2027 = $GstarCad2027InstallDir }
}
if (-not $dir2027) {
    $dir2027 = Find-GcadDir -RegRoot 'HKLM:\SOFTWARE\GstarSoft\GstarCAD\R27' `
        -NamePatterns @('CAD 2027') `
        -FallbackPaths @('D:\工作软件\浩辰CAD\浩辰CAD 2027', 'D:\工作软件\浩辰CAD 2027', 'C:\Program Files\GstarSoft\GstarCAD 2027')
}

if (-not $dir2027) { throw "未找到浩辰 CAD 2027 安装目录，无法构建 net8 版本。请用 -GstarCad2027InstallDir 指定。" }

Write-Host "=== [2/2] 构建 net8.0-windows（浩辰 CAD 2027）：$dir2027"
$sdkDotnet = $null
if (-not [string]::IsNullOrWhiteSpace($DotNetSdkDir)) {
    if (Test-Path (Join-Path $DotNetSdkDir 'dotnet.exe')) { $sdkDotnet = Join-Path $DotNetSdkDir 'dotnet.exe' }
}
if (-not $sdkDotnet) {
    # 优先用户级 SDK，其次系统 dotnet（须含 SDK）
    foreach ($c in @('E:\软件开发\dotnet-sdk-8', "$env:LOCALAPPDATA\Microsoft\dotnet", 'C:\Program Files\dotnet')) {
        $exe = Join-Path $c 'dotnet.exe'
        if (Test-Path $exe) {
            $sdks = & $exe --list-sdks 2>$null
            if ($LASTEXITCODE -eq 0 -and $sdks) { $sdkDotnet = $exe; break }
        }
    }
}
if (-not $sdkDotnet) { throw "未找到 .NET 8 SDK（dotnet.exe）。请用 -DotNetSdkDir 指定 SDK 目录。" }

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
& $sdkDotnet build $net8Project -c $Configuration -v minimal --nologo "/p:GstarCad2027InstallDir=$dir2027" /clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { throw "net8 build failed with exit code $LASTEXITCODE." }

$net8Dll = Join-Path $packageDir "net8\GstarCadDrawingLibrary.dll"
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $net8Dll) | Out-Null
Copy-Item -LiteralPath (Join-Path $projectDir "bin\net8\GstarCadDrawingLibrary.dll") -Destination $net8Dll -Force

# GBK/GB2312 编码支持：.NET 8 默认不含代码页，读取 GBK 台账需随包部署 CodePages。
# 该程序集属于共享运行时，不会出现在 bin\net8 输出目录，需从运行时目录显式取。
$codePagesDest = Join-Path (Split-Path -Parent $net8Dll) "System.Text.Encoding.CodePages.dll"
$codePagesSrc = Get-ChildItem -Path "$env:ProgramFiles\dotnet\shared\Microsoft.NETCore.App\8.*\System.Text.Encoding.CodePages.dll" -ErrorAction SilentlyContinue |
    Sort-Object { [version]($_.Directory.Name) } -Descending | Select-Object -First 1
if (-not $codePagesSrc) {
    foreach ($c in @('C:\Program Files\dotnet', 'E:\软件开发\dotnet-sdk-8', "$env:LOCALAPPDATA\Microsoft\dotnet")) {
        $hit = Get-ChildItem -Path (Join-Path $c 'shared\Microsoft.NETCore.App\8.*\System.Text.Encoding.CodePages.dll') -ErrorAction SilentlyContinue |
            Sort-Object { [version]($_.Directory.Name) } -Descending | Select-Object -First 1
        if ($hit) { $codePagesSrc = $hit; break }
    }
}
if ($codePagesSrc) {
    Copy-Item -LiteralPath $codePagesSrc.FullName -Destination $codePagesDest -Force
    Write-Host "    已随包附带 GBK 编码组件：$($codePagesSrc.FullName)"
} else {
    Write-Host "    [警告] 未找到 System.Text.Encoding.CodePages.dll，GBK 台账将无法读取。" -ForegroundColor Yellow
}
$built += 'net8'

# ---------- 打包脚本与说明 ----------
foreach ($f in @('install.ps1','install.bat','uninstall.ps1','uninstall.bat','README.md')) {
    $src = Join-Path $projectDir $f
    if (Test-Path -LiteralPath $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $packageDir $f) -Force
    }
}

Write-Host ''
Write-Host "构建完成（目标：$($built -join ' + ')）" -ForegroundColor Green
Write-Host "package 目录：$packageDir"
Get-ChildItem $packageDir -Recurse -File | Select-Object FullName, Length | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
