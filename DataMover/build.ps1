# 编译 DataMover.exe（使用系统自带 csc，无需安装任何东西）
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$dir = $PSScriptRoot
& $csc /nologo /target:winexe /codepage:65001 /optimize+ `
    /out:"$dir\DataMover.exe" /win32manifest:"$dir\app.manifest" /win32icon:"$dir\DataMover.ico" `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "$dir\DataMover.cs"
if ($LASTEXITCODE -eq 0) { "编译成功: $dir\DataMover.exe" } else { throw "编译失败" }
