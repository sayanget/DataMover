<#
.SYNOPSIS
  把 C 盘的文件夹迁移到其他分区，并在原位置创建目录联接(Junction)，软件无感知。

.EXAMPLE
  .\Move-FolderWithLink.ps1 -Source "C:\Users\me\AppData\Local\SomeApp" -TargetRoot "D:\C_Moved"
  .\Move-FolderWithLink.ps1 -Source "C:\Users\me\AppData\Local\SomeApp" -TargetRoot "D:\C_Moved" -WhatIf
  还原: .\Move-FolderWithLink.ps1 -Source "C:\Users\me\AppData\Local\SomeApp" -Restore
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$Source,
    [string]$TargetRoot = "D:\C_Moved",
    [switch]$Restore
)
$ErrorActionPreference = 'Stop'
$Source = $Source.TrimEnd('\')

function Test-Link($p) {
    (Get-Item $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint
}

# ---------- 还原 ----------
if ($Restore) {
    if (-not (Test-Link $Source)) { throw "$Source 不是联接，无需还原" }
    $real = (Get-Item $Source -Force).Target | Select-Object -First 1
    (Get-Item $Source -Force).Delete()              # 只删联接，不删数据
    robocopy $real $Source /E /COPY:DAT /DCOPY:DAT /R:1 /W:1 /NFL /NDL | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "还原复制失败 robocopy=$LASTEXITCODE" }
    Remove-Item $real -Recurse -Force
    Write-Host "已还原到 $Source"; return
}

# ---------- 迁移 ----------
if (-not (Test-Path $Source -PathType Container)) { throw "源目录不存在: $Source" }
if (Test-Link $Source) { throw "$Source 已经是联接，跳过" }

$blocked = @($env:SystemRoot, "$env:SystemDrive\Program Files", "$env:SystemDrive\Program Files (x86)",
             "$env:SystemDrive\Users", "$env:SystemDrive\ProgramData", "$env:SystemDrive\")
if ($blocked -contains $Source) { throw "禁止迁移系统关键目录: $Source" }

$drive = Split-Path $Source -Qualifier                       # C:
$rel   = $Source.Substring($drive.Length).TrimStart('\')
$dest  = Join-Path $TargetRoot ($drive.TrimEnd(':') + "\" + $rel)   # D:\C_Moved\C\Users\...
if (Test-Path $dest) { throw "目标已存在: $dest" }

# 提示占用进程
$busy = Get-Process | Where-Object { try { $_.Path -and $_.Path.StartsWith($Source, 'OrdinalIgnoreCase') } catch { $false } }
if ($busy) { throw "以下进程正在使用该目录，请先退出: $($busy.Name -join ', ')" }

$size = (Get-ChildItem $Source -Recurse -Force -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum -ErrorAction SilentlyContinue).Sum
Write-Host ("源: {0}`n目标: {1}`n大小: {2:N1} MB" -f $Source, $dest, ($size/1MB))

if ($PSCmdlet.ShouldProcess($Source, "移动到 $dest 并创建联接")) {
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    robocopy $Source $dest /E /COPY:DATSO /DCOPY:DAT /R:1 /W:1 /NFL /NDL /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "复制失败 robocopy=$LASTEXITCODE，原目录未改动" }

    $bak = "$Source.__bak"
    try { Rename-Item $Source $bak -ErrorAction Stop }        # 先改名，被占用会失败
    catch {
        Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue   # 清掉半份复制，可重试
        throw "目录正被程序占用(请退出相关软件后重试): $Source"
    }
    try {
        New-Item -ItemType Junction -Path $Source -Target $dest | Out-Null
    } catch {
        Rename-Item $bak $Source; throw "创建联接失败，已回滚: $_"
    }
    Remove-Item $bak -Recurse -Force
    Write-Host "完成: $Source  ->  $dest" -ForegroundColor Green
}
