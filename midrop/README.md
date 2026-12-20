# HyperFluent MiDropExt 0.6.2

2026-12-18 改编自 [MIPCPlus v3.0.5](https://github.com/Higanoneko/MIPCPlus/tree/v3.0.5/midrop)，提交 `69e6d5e759d8c3c2182abb4a4715da7d4c290aae`。扩展及其改动按 GNU GPL v3 提供，原始许可和 cnbluefire 的声明见扩展目录的 `LICENSE` 和 `NOTICE.txt`。不对适用性作担保。

Windows 11 文件和文件夹菜单使用上游 `IExplorerCommand`。系统分享目标接收 StorageItems。两个入口共用一个独立进程，收齐所有路径后调用上层目录的 `HyperFluent.Desktop.exe --send`。不写临时文件，不拼接 shell 命令，超过 Windows 进程命令行上限时整批报错。用户在窗口中选设备并确认后才开始发送。

`Prepare.ps1` 从指定提交提取文件，重设包身份、COM 类和应用名，适配 Rust 1.90 的原子操作名称。`dispatch.rs` 替换了上游的客户端查找与转发逻辑。发布时随扩展提供自绘互传图标 MiDrop.ico 和 Logo.png，注册时不写安装目录。未嵌入原厂图标、签名证书、补丁工具或上游安装器。

仓库中先执行 `.\midrop\Prepare.ps1`，再在 `midrop` 内执行 `cargo build --release --locked`。发布包内的 `MiDropExt-source` 已包含改动后的源码，可直接在该目录执行构建命令。将 `target\release` 中的 `MiDropShare.exe` 和 `mipcplus_midrop.dll` 与 `target\source\AppxManifest.xml` 放在桌面程序旁的 `MiDropExt` 子目录。

0.6.2 沿用 0.4.0 的包身份和 COM 类标识。若已经在 Windows「自定义菜单」将「使用小米互传发送」移至一级菜单，升级时优先就地更新注册，保留原有排序。菜单层级由 Windows 管理。
