# 浩辰 CAD 辅助工具插件 - 卸载自动加载脚本
# 功能：从各已安装浩辰版本（2024/R24、2027/R27）的 gcad.lsp 中移除本插件自动加载项，
#       并删除已安装的插件 DLL（不影响浩辰 CAD 其他内容）

$ErrorActionPreference = 'Stop'

$installDir = 'E:\软件开发\浩辰CAD图纸库插件\install'
$lspMarker  = 'GstarCadDrawingLibrary-AutoLoad'

$regKeys = @('R24', 'R27')

function Find-GcadDirs {
    param([string]$RegKey)
    $found = @()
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
                if ($loc -and (Test-Path (Join-Path $loc 'gcad.exe')) -and ($found -notcontains $loc)) {
                    $found += $loc
                }
            }
        }
    }
    return $found
}

foreach ($key in $regKeys) {
    foreach ($gcadDir in (Find-GcadDirs -RegKey $key)) {
        $gcadLsp = Join-Path $gcadDir 'Support\gcad.lsp'
        if (Test-Path $gcadLsp) {
            $lines = Get-Content $gcadLsp -Encoding UTF8 | Where-Object {
                $_ -notlike "*$lspMarker*" -and $_ -notlike "*GstarCadDrawingLibrary*"
            }
            Set-Content -Path $gcadLsp -Value $lines -Encoding UTF8
            Write-Host "已从 $gcadLsp 移除自动加载项"
        }
    }
}

$removed = $false
foreach ($dll in @(
    (Join-Path $installDir 'GstarCadDrawingLibrary-net48.dll'),
    (Join-Path $installDir 'GstarCadDrawingLibrary-net8.dll'),
    (Join-Path $installDir 'GstarCadDrawingLibrary.dll')
)) {
    if (Test-Path -LiteralPath $dll) {
        Remove-Item -LiteralPath $dll -Force
        Write-Host "已删除 $dll"
        $removed = $true
    }
}

Write-Host ''
Write-Host '卸载完成。重启浩辰 CAD 后插件不再加载。' -ForegroundColor Green
