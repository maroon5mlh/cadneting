param(
    [string]$AcadDir = "",
    [string]$OutDir  = ""
)

# 编 AutoCAD 2022（R24.1 / .NET Framework 4.8）用的那一份。
# 与 build.ps1 的区别只有三点：目标框架 net48、引用 2022 的 ac*mgd、产物进 Windows2022。

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

function Find-Acad2022 {
    if ($env:ACAD_DIR_2022 -and (Test-Path (Join-Path $env:ACAD_DIR_2022 "acmgd.dll"))) {
        return $env:ACAD_DIR_2022
    }

    # 注册表里 2022 挂在 R24.1 下面
    foreach ($r in @('HKLM:\SOFTWARE\Autodesk\AutoCAD\R24.1', 'HKLM:\SOFTWARE\WOW6432Node\Autodesk\AutoCAD\R24.1')) {
        if (-not (Test-Path $r)) { continue }
        foreach ($prod in Get-ChildItem $r) {
            $loc = (Get-ItemProperty $prod.PSPath -Name AcadLocation -ErrorAction SilentlyContinue).AcadLocation
            if ($loc -and (Test-Path (Join-Path $loc "acmgd.dll"))) { return $loc.TrimEnd('\') }
        }
    }

    foreach ($guess in @('C:\Program Files\Autodesk\AutoCAD 2022',
                         'D:\Program Files\Autodesk\AutoCAD 2022',
                         'D:\CAD2017\AutoCAD 2022',
                         'D:\cad插件开发\libs2022')) {
        if (Test-Path (Join-Path $guess "acmgd.dll")) { return $guess }
    }
    return $null
}

if ([string]::IsNullOrWhiteSpace($AcadDir)) {
    $AcadDir = Find-Acad2022
    if (-not $AcadDir) {
        Write-Host "未找到 AutoCAD 2022 的程序集（acmgd.dll / acdbmgd.dll / accoremgd.dll）。" -ForegroundColor Red
        Write-Host "三种做法，任选其一：" -ForegroundColor Yellow
        Write-Host '  1) 本机装了 2022：build2022.cmd "C:\Program Files\Autodesk\AutoCAD 2022"'
        Write-Host '  2) 从 2022 机器上把上面三个 dll 拷到 D:\cad插件开发\libs2022\，再 build2022.cmd'
        Write-Host '  3) 设环境变量 ACAD_DIR_2022 指向那个目录'
        exit 1
    }
    Write-Host "自动识别 AutoCAD 2022: $AcadDir" -ForegroundColor DarkGray
}

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $stamp  = Get-Date -Format "yyyyMMdd_HHmmss"
    $OutDir = Join-Path $root "build\2022_$stamp"
}

Write-Host "编译（net48）到: $OutDir" -ForegroundColor Cyan

dotnet build (Join-Path $root "src\Nesting.AutoCAD\Nesting.AutoCAD.csproj") `
    -c Release -f net48 -p:OutDir="$OutDir\" -p:AcadDir22="$AcadDir" -v m

if ($LASTEXITCODE -ne 0) {
    Write-Host "编译失败" -ForegroundColor Red
    exit $LASTEXITCODE
}

# 只留运行时需要的文件
Get-ChildItem $OutDir -File |
    Where-Object { $_.Extension -eq ".pdb" -or $_.Name -like "*.deps.json" -or $_.Extension -eq ".xml" } |
    Remove-Item -Force -ErrorAction SilentlyContinue

# 同步到 bundle 的 2022 目录。net48 版依赖 System.Text.Json 等一串垫片，
# 必须整目录拷过去，漏一个 NETLOAD 就报"无法加载文件或程序集"。
$bundleWin = Join-Path $root "CadNesting.bundle\Contents\Windows2022"
New-Item -ItemType Directory -Force -Path $bundleWin | Out-Null
Get-ChildItem $OutDir -Filter *.dll | ForEach-Object { Copy-Item $_.FullName $bundleWin -Force }

Set-Content -Path (Join-Path $root "build\latest2022.txt") -Value $OutDir -Encoding utf8

Write-Host ""
Write-Host "产物:" -ForegroundColor Green
Get-ChildItem $OutDir -File | ForEach-Object {
    "  {0,-46} {1,10:N1} KB" -f $_.Name, ($_.Length / 1KB)
}
Write-Host ""
Write-Host "在 AutoCAD 2022 里 NETLOAD 这个文件:" -ForegroundColor Yellow
Write-Host "  $(Join-Path $OutDir 'Nesting.AutoCAD.dll')" -ForegroundColor Yellow
Write-Host "或把整个 CadNesting.bundle 拷到 %AppData%\Autodesk\ApplicationPlugins\（2022 会自动挑 R24.1 那一段）" -ForegroundColor DarkGray
