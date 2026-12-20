<div align="center">
  <img src="desktop/Assets/HyperFluent.svg" width="84" alt="">
  <h1>HyperFluent</h1>
  <p><strong>在 Windows 上，接着用你的小米手机和平板。</strong></p>
  <p>手机上复制，电脑上粘贴。右键把文件发给平板，或让它成为第二块屏幕。</p>
  <p>
    <a href="https://github.com/xiaobaiwud12/HyperFluent/releases/latest"><img alt="下载最新版" src="https://img.shields.io/github/v/release/xiaobaiwud12/HyperFluent?label=Download&amp;color=0078D4&amp;style=flat-square"></a>
    <img alt="Windows 10 / 11 · x64" src="https://img.shields.io/badge/Windows_10_%2F_11-x64-0078D4?style=flat-square">
    <a href="LICENSE"><img alt="GPL-3.0-or-later" src="https://img.shields.io/badge/license-GPL--3.0--or--later-6559BD?style=flat-square"></a>
  </p>
  <p>
    <a href="https://github.com/xiaobaiwud12/HyperFluent/releases/latest"><strong>下载 MSI 或 ZIP</strong></a>　·　
    <a href="#快速开始">快速开始</a>　·　
    <a href="docs/guide.md">使用手册</a>　·　
    <a href="https://github.com/xiaobaiwud12/HyperFluent/issues">反馈问题</a>
  </p>
</div>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/home-dark.png">
  <img src="docs/images/home-light.png" width="100%" alt="HyperFluent 首页：管理手机和平板，拖放文件到小米互传，查看剪贴板和传输任务">
</picture>
<p align="center"><sub>HyperFluent 0.6.2 · WinUI 3 界面截图，设备与内容使用示例数据 · <a href="docs/images/home-light.png">浅色</a> / <a href="docs/images/home-dark.png">深色</a></sub></p>

**HyperFluent 是小米电脑管家的非官方 Windows 前端。** 它把常用的互联操作放进资源管理器、系统托盘和快捷键里。你可以保留原版管家，也可以只部署互联所需的原厂组件，日常使用无需打开原版主窗口。

它也可以在非小米 Windows 11 电脑上使用。双向复制文字、文件互传等连接和传输仍由小米原厂组件负责，HyperFluent 负责提供更简洁的桌面入口。性能档位、键盘背光等本机控制通过独立的机型插件扩展，插件可以从 GitHub 下载，也可以由开发者本地构建后导入和启停，不需要把厂商适配写死在 HyperFluent 主程序中。

## 留在当前窗口，接着做事

<table>
  <tr>
    <td width="48%" valign="top">
      <h3>在电脑上粘贴手机里的内容</h3>
      <p>在编辑器里按 <kbd>Alt</kbd> + <kbd>V</kbd>，按来源设备和内容预览找到刚复制的那一条，点一下就能粘贴到原来的输入位置。</p>
      <img src="docs/images/clipboard.png" width="100%" alt="跨设备剪贴板按来源显示手机和平板上的文字、链接与文件">
    </td>
    <td width="52%" valign="top">
      <h3>从资源管理器直接发送</h3>
      <p>在 Windows 11 里选中文件或文件夹，右键选择「使用小米互传发送」，再点接收设备。刚截好的图也可以直接粘贴到首页发送。</p>
      <img src="docs/images/send.png" width="100%" alt="小米互传发送窗口展示待发送的 PDF 和照片，可选择手机或平板接收">
    </td>
  </tr>
</table>

## 从托盘管理设备

<table>
  <tr>
    <td width="38%"><img src="docs/images/control.png" width="100%" alt="深色控制中心：性能档位、我的设备和可编辑的快捷功能"></td>
    <td valign="middle">
      <h3>让平板成为第二块屏幕</h3>
      <p>单击托盘图标打开控制中心，点平板卡片就能查看可用操作。扩展屏幕放参考资料，镜像屏幕展示同一份内容，或直接与平板共享键鼠。</p>
      <h3>把常用操作放在手边</h3>
      <p>点「编辑」调整快捷功能，把剪贴板、妙享桌面或热点共享放到顺手的位置。右键互联快捷功能可直达对应设置。</p>
      <h3>按机型显示硬件控制</h3>
      <p>支持的电脑可直接切换性能档位。硬件适配采用可导入的插件机制，当前随包提供已验证的 <a href="docs/hardware-plugins.md">ThinkBook 14 G6+ AHP（21LF）示例</a>，其他厂商可以独立开发和发布插件。</p>
    </td>
  </tr>
</table>

## 快速开始

1. **下载并启动。** 在 [Releases](https://github.com/xiaobaiwud12/HyperFluent/releases/latest) 选择 **MSI** 安装，或完整解压 **ZIP** 后运行 `HyperFluent.Desktop.exe`。支持 Windows 10 2004 及以上的 x64 系统，两个版本均已包含前端运行环境。
2. **选择互联方式。** 已安装适配版本的小米电脑管家，可选「接管互联」，或在高级选项中保留原版入口。没有安装则选「独立部署」，由向导从小米官网下载或读取本地安装包。只用硬件控制可选「仅本地功能」。
3. **连上第一台设备。** 按向导提示登录小米账号，打开首页的「全部设备」。想试试跨设备粘贴？在「工具 → 跨设备剪贴板」开启同步，先在手机上复制一段文字，再在电脑的记事本里按 <kbd>Alt</kbd> + <kbd>V</kbd>。

> [!IMPORTANT]
> 互联依赖小米原厂运行时，项目不附带小米安装包或驱动。默认推荐 **6.0.2.47**，**6.0.0.39** 仍可在高级选项中手动选择。投屏和键鼠共享取决于设备、权限及驱动。上图的剪贴板小窗适用于独立互联；由原版管家负责互联时使用原版窗口。

<details>
<summary><strong>常见问题</strong></summary>

**非小米电脑可以用吗？**

可以尝试独立部署。项目在非小米 Windows 11 电脑上实测过双向文本复制和文件互传。硬件控制按机型插件适配，不代表所有电脑都支持图中的性能档位。

**如何添加自己的机型插件？**

从 GitHub 下载包含 `plugin.json` 和 DLL 的插件 ZIP，在「性能与硬件」的「机型插件」区域导入。开发者可以参考 [插件开发文档](docs/hardware-plugins.md) 实现 `IHardwarePlugin`，把本地构建的 DLL 直接导入，或复制到用户插件目录后由 HyperFluent 扫描。插件可以单独启用或停用，状态在下次启动时生效。

**需要另外安装 MIPCPlus 吗？**

日常互传和剪贴板不需要。部分可选增强通过外部 MIPCPlus CLI 执行，首次配置不会自动应用补丁。详见 [MIPCPlus 集成说明](docs/mipcplus-adoption.md)。

**为什么手机的音频接力列表里有两台同名电脑？**

有线和 Wi-Fi 同时连接时可能出现重复设备，其中一项无法连接。可以先只保留能正常接力的那条网络连接。

**卸载会移除原版管家吗？**

接管与共存模式保留原厂安装。独立部署会清理托管组件并退出已核实的托管账号，可能影响本机同账号应用。请先结束传输并保留对应的原厂安装包，详见[卸载说明](docs/guide.md#卸载)。

</details>

## 开发与致谢

界面使用 **WinUI 3**，**Rust** 核心负责组件校验、部署和服务管理。硬件适配通过 `IHardwarePlugin` 扩展，插件可以独立发布、导入和管理。欢迎[报告问题](https://github.com/xiaobaiwud12/HyperFluent/issues)或贡献硬件适配。提交日志和截图前请隐去账号、设备名和个人路径。

[构建与打包](docs/guide.md#环境与构建) · [硬件插件开发](docs/hardware-plugins.md) · [首次配置设计](docs/first-run.md) · [第三方声明](THIRD-PARTY.md)

感谢 [MIPCPlus](https://github.com/Higanoneko/MIPCPlus) 提供 MiDropExt 的实现，以及 [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) 提供部分图标。HyperFluent 自有代码采用 [GPL-3.0-or-later](LICENSE)，小米相关商标与软件归各自权利人所有。
