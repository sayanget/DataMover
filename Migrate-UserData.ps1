<#
.SYNOPSIS
  把当前用户在 C 盘的数据整体迁到 E 盘，原位置留联接，之后所有读写都落在 E 盘。
  处理范围: 用户目录第一层(文档/下载/桌面/.xxx 配置等) + AppData\Local / Roaming / LocalLow 的第一层子目录。
  默认只预览，加 -Execute 才执行。需管理员权限；依赖同目录的 Move-FolderWithLink.ps1。

.EXAMPLE
  .\Migrate-UserData.ps1                       # 预览，目标 E:\UserData
  .\Migrate-UserData.ps1 -Execute              # 执行
  .\Migrate-UserData.ps1 -Execute -MinSizeMB 5 # 连小目录也迁
#>
#Requires -RunAsAdministrator
param(
    [string]$TargetRoot = 'E:\UserData',
    [int]$MinSizeMB = 20,
    # 只迁移名字匹配的目录(支持通配符)；不指定则处理全部候选目录
    [string[]]$Include = @(),
    # 按目录名排除(支持通配符)。默认排除: 当前会话在用的 .claude、显卡驱动相关、安装器缓存、带反作弊的 Roblox
    [string[]]$Exclude = @('.claude','AMD','comgr','Package Cache','Roblox'),
    [switch]$Execute
)
$ErrorActionPreference = 'Stop'
$mover = Join-Path $PSScriptRoot 'Move-FolderWithLink.ps1'
if (-not (Test-Path (Split-Path $TargetRoot -Qualifier))) { throw "目标盘不存在: $TargetRoot" }
$userDir = $env:USERPROFILE

# 绝不迁移: 系统/Windows 自管、UWP 沙盒、临时、同步盘
$skipTop = 'AppData','OneDrive','Application Data','Local Settings','Cookies','NetHood','PrintHood','Recent','SendTo','Start Menu','Templates','My Documents'
$skipApp = 'Microsoft','Packages','Temp','Comms','ConnectedDevices','PlaceholderTileLogoFolder','Publishers','VirtualStore','TileDataLayer','D3DSCache'

function Get-SizeMB($p) {
    ((Get-ChildItem $p -Recurse -Force -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum -ErrorAction SilentlyContinue).Sum) / 1MB
}
function Test-Link($i) { [bool]($i.Attributes -band [IO.FileAttributes]::ReparsePoint) }

$cands = @()
Get-ChildItem $userDir -Directory -Force -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notin $skipTop -and -not (Test-Link $_) } | ForEach-Object { $cands += $_ }
foreach ($sub in 'Local','Roaming','LocalLow') {
    $root = Join-Path $userDir "AppData\$sub"
    Get-ChildItem $root -Directory -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -notin $skipApp -and -not (Test-Link $_) } | ForEach-Object { $cands += $_ }
}

"正在统计大小..."
$list = foreach ($c in $cands) {
    $s = Get-SizeMB $c.FullName
    if ($s -ge $MinSizeMB) { [pscustomobject]@{ MB = [math]::Round($s); Path = $c.FullName } }
}
$list = $list | Where-Object { $p = $_.Path; (-not $Include) -or ($Include | Where-Object { (Split-Path $p -Leaf) -like $_ }) } | Where-Object { $p = $_.Path; -not ($Exclude | Where-Object { (Split-Path $p -Leaf) -like $_ }) } | Sort-Object MB -Descending
if (-not $list) { "没有超过 $MinSizeMB MB 的可迁移目录"; return }

$list | Format-Table @{n='MB';e={'{0:N0}' -f $_.MB};a='Right'}, Path -AutoSize
"合计 {0:N1} GB，目标 {1}" -f (($list | Measure-Object MB -Sum).Sum/1024), $TargetRoot

if (-not $Execute) { "`n以上为预览。请先退出尽可能多的软件(浏览器、IM、IDE、云盘等)，再加 -Execute 执行。"; return }

$ok = @(); $fail = @()
foreach ($i in $list) {
    Write-Host "`n>>> $($i.Path)  ($($i.MB) MB)"
    try { & $mover -Source $i.Path -TargetRoot $TargetRoot; $ok += $i.Path }
    catch { Write-Warning $_; $fail += $i.Path }
}
"`n===== 完成 $($ok.Count) 个，跳过 $($fail.Count) 个 ====="
if ($fail) { "被占用/失败的目录(退出相关软件后重跑本脚本即可，已迁的会自动跳过):"; $fail }
