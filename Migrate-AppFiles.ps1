<#
.SYNOPSIS
  扫描某软件遗留在 C 盘的关联目录，并全部迁移到该软件自己的安装目录下(原位置留联接)。
  默认只扫描列出(预览)，加 -Execute 才真正迁移。依赖同目录的 Move-FolderWithLink.ps1。

.EXAMPLE
  .\Migrate-AppFiles.ps1 -InstallDir "E:\Apps\cursor" -Keyword cursor,anysphere
  .\Migrate-AppFiles.ps1 -InstallDir "E:\Apps\cursor" -Keyword cursor,anysphere -Execute
#>
param(
    [Parameter(Mandatory)][string]$InstallDir,
    [Parameter(Mandatory)][string[]]$Keyword,
    [switch]$Execute
)
$ErrorActionPreference = 'Stop'
$mover = Join-Path $PSScriptRoot 'Move-FolderWithLink.ps1'
$InstallDir = $InstallDir.TrimEnd('\')
if ((Split-Path $InstallDir -Qualifier) -ieq $env:SystemDrive) { throw "安装目录本身就在系统盘，没有迁移意义" }

# 搜索根：只看这些位置的第一层目录，避免误伤
$roots = @($env:APPDATA, $env:LOCALAPPDATA, "$env:LOCALAPPDATA\Programs",
           "$env:USERPROFILE\AppData\LocalLow", $env:ProgramData, $env:USERPROFILE,
           [Environment]::GetFolderPath('MyDocuments'))
$pat = ($Keyword | ForEach-Object { [regex]::Escape($_) }) -join '|'

$found = foreach ($r in ($roots | Select-Object -Unique)) {
    Get-ChildItem $r -Directory -Force -ErrorAction SilentlyContinue |
      Where-Object { $_.Name -match $pat -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } |
      Where-Object { $_.FullName -notlike "$InstallDir*" }
}
if (-not $found) { Write-Host "未在 C 盘发现关联目录"; return }

"`n发现以下 C 盘关联目录:"
$found | ForEach-Object {
    $s = (Get-ChildItem $_.FullName -Recurse -Force -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum -ErrorAction SilentlyContinue).Sum
    "{0,10:N0} MB  {1}" -f ($s/1MB), $_.FullName
}

# 提示无法用联接处理的部分
foreach ($k in $Keyword) {
    foreach ($p in "HKCU:\Software\$k", "HKLM:\SOFTWARE\$k") {
        if (Test-Path $p) { Write-Host "[提示] 注册表项 $p 无法迁移(体积很小，可忽略)" -ForegroundColor DarkYellow }
    }
}

if (-not $Execute) { Write-Host "`n以上为预览。确认无误后加 -Execute 执行；请先彻底退出该软件及其后台进程。" -ForegroundColor Cyan; return }

$target = Join-Path $InstallDir '_C_Data'
foreach ($d in $found) {
    Write-Host "`n>>> $($d.FullName)"
    try { & $mover -Source $d.FullName -TargetRoot $target }
    catch { Write-Warning "跳过: $_" }
}
Write-Host "`n全部处理完成，数据位于 $target" -ForegroundColor Green
