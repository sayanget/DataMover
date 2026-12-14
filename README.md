# DataMover - C 盘用户数据迁移工具

把当前用户在 C 盘的大目录(AppData、用户目录下的配置/缓存等)迁到其他分区，
并在原位置留下 NTFS 目录联接(Junction)，软件无感知，之后读写都落在新分区。

## 带界面的程序 (DataMover/)
- 双击运行，需管理员权限；扫描、勾选、迁移、还原，并显示进度、速度和剩余时间
- 迁移前检测目录占用，失败自动回滚；可随时还原
- 支持中文 / English，右上角按钮随时切换(默认跟随系统界面语言)
- 编译: 运行 `DataMover/build.ps1` (用系统自带 csc，无需安装其他东西)
- 重新生成图标: `DataMover/make-icon.ps1`

## 命令行脚本
- `Migrate-UserData.ps1`  批量迁移当前用户数据，支持 `-Include` / `-Exclude`，默认仅预览，加 `-Execute` 执行
- `Migrate-AppFiles.ps1`  按软件关键字查找其遗留在 C 盘的目录并迁到该软件安装目录
- `Move-FolderWithLink.ps1`  迁移单个目录并建联接，`-Restore` 还原

## 注意
- 目标盘须为 NTFS 固定盘；先退出相关软件，被占用的目录会被跳过
- 不要迁移 Windows、Program Files 等系统目录；迁移前请备份重要数据
