# 适配硬件插件

一个插件负责一项控制。主窗口「性能与硬件」和托盘共用同一组实例，界面由 [HardwareControls.cs](../desktop/HardwareControls.cs) 生成。插件通过独立目录和 `plugin.json` 清单加载，适配代码不需要写入 HyperFluent 主程序或重新编译主程序。

## 安装和管理插件

- 从 GitHub 下载插件 ZIP，在主窗口「性能与硬件 → 机型插件」选择「导入插件」。
- 本地开发时可以直接选择构建出的 DLL。若 DLL 旁边有 `plugin.json`，应用会一并复制；没有清单时会按 DLL 文件名生成本地清单。
- 也可以把插件目录复制到 `%LOCALAPPDATA%\HyperFluent\Plugins\<插件目录>`。目录根部必须包含 `plugin.json` 和入口 DLL。
- 在「机型插件」区域可以停用或重新启用插件，也可以打开用户插件目录。新插件和启停状态在下次启动 HyperFluent 后生效。
- 插件包应包含自己的依赖 DLL。入口程序集必须位于插件目录内，清单中的路径不能指向目录外的文件。

清单最小示例：

```json
{
  "id": "vendor-model",
  "name": "厂商型号适配",
  "version": "0.1.0",
  "entryAssembly": "Vendor.Hardware.dll",
  "description": "提供性能档位和键盘背光控制"
}
```

## 从 21LF 示例开始

1. 参考 [ThinkBook 工程](../plugins/ThinkBook/HyperFluent.ThinkBook.csproj)，在 `plugins/<厂商>/` 新建 `net10.0-windows` 类库，引用 `../../hardware/HyperFluent.Hardware.csproj`。只引入本机接口需要的依赖，并把插件发布为独立 DLL。
2. 实现 [IHardwarePlugin](../hardware/IHardwarePlugin.cs)。参照 [ThinkBookModes.cs](../plugins/ThinkBook/ThinkBookModes.cs) 将识别、读取、写入留在插件内。避免把厂商分支写入两套 UI。
3. 添加 `plugin.json`，填写稳定的 `id`、版本、入口 DLL 和适配范围。不要依赖桌面工程的编译期注册。
4. 执行 `dotnet build plugins/<厂商>/<插件工程>.csproj -c Release`，将 DLL、依赖和清单放进同一目录或 ZIP。导入后重启 HyperFluent，再用主窗口和 `--control-center` 验证同一硬件。

## 接口约定

| 成员 | 约定 |
| --- | --- |
| `Name`、`Provider` | 分别显示功能名与机型或服务来源。 |
| `ShowInOverview` | 默认开启。次要控制设为 `false` 后仍可在主窗口和托盘硬件详情中操作。 |
| `ReadAsync()` | 不适用返回 `null`。已匹配但服务未启动、权限不足或协议异常时抛出可说明原因的异常，如 `InvalidOperationException` 或 `InvalidDataException`。禁止伪造默认档位。 |
| `HardwareState(Current, Choices)` | 当前值来自硬件。每项 `HardwareOption(Value, Label)` 的整数值唯一且稳定，文字包含必要的单位。只能列出当前条件允许选择的值。 |
| `SetAsync(int value)` | 写前核对目标和供电条件。厂商拒绝或调用失败时报告原因。界面在写入后重新读取并比对 `Current`，不能用缓存的目标值代替读回。 |

例如 21LF 在电池供电时提供以下三个档位。只有确认接入交流电时才加入极客模式。值是服务的档位编码，和按钮下标无关。

```csharp
List<HardwareOption> choices = [new(1, "节能"), new(0, "智能"), new(3, "性能")];
if (power.AcLine == 1) choices.Add(new(4, "极客"));
return new HardwareState(mode, choices);
```

最多五项会渲染为按钮，是否出现在托盘总览由 `ShowInOverview` 决定。更多选项只在详情页显示滑块和应用按钮，滑块按列表顺序取值。亮度等选项应有序且包含当前值。

## 适配边界

- 21LF 要求 BIOS 厂商 `LENOVO`、产品 `21LF`、运行中的 `LenovoProcessManagement` 和 `PowerSlider` 版本至少 8192。依据 `ITS_FN_Capability` 的 `0x10` 位选择 `ITS_CurrentSettingV` 或 `ITS_CurrentSetting`。智能、节能、性能、极客对应控制命令 163、164、165、172。不要照搬到未验证的联想机型。
- [键盘背光](../plugins/ThinkBook/KeyboardBacklight.cs) 与性能档位共用 [21LF 机型判断](../plugins/ThinkBook/ThinkBook21LF.cs)。仅在 EnergyDrv 的 KBLC 能力为 `0x07` 且当前状态有效时支持四档。读取用 `0x32`，写入用 `0x33 | (档位 << 16)`，返回状态的位 1–2 表示当前档位。其他能力值不可套用此编码。
- [XiaomiModes](../desktop/XiaomiModes.cs) 通过原厂 `XiaomiHost` 读写档位。机型识别、设备服务安装和档位选择是三个不同的判断，见[小米性能档位](#小米性能档位)。
- [PanelBrightness](../desktop/PanelBrightness.cs) 仅控制唯一活动内屏。按 WMI 提供的亮度级别生成列表，写入方法可能没有返回对象，结果以重新查询为准。
- 阻塞调用移出 UI 线程。跨进程调用沿用宿主校验和超时。不要擅自提权、改 BIOS、改启动类型或切换 Windows 电源计划。

## 小米性能档位

对照两版 `XiaomiPCManager.dll` 中的 `PerformanceModeModelProvider`，按 `BaseBoardProduct` → `SystemSKU` → `SystemProductName` 的顺序读取 BIOS，取第一个独立的 `TM` 加四位数字。未匹配时不展示小米档位。匹配到型号不等于可以安装设备服务，也不等于该型号已实测。

独立部署从所选原包的 `support_tm_list` 判断能否安装[小米设备服务](guide.md#服务归属与清理)，不依赖账号登录。版本对应关系见 [adapter.rs](../src/adapter.rs)。

| 原包 | 设备服务 EXE 版本 | 安装清单举例 | 性能分组差异 |
| --- | --- | --- | --- |
| 6.0.2.47 | 4.1.1.870 | 包含 TM2420、TM2431 | TM2431 固定进现代组 |
| 6.0.0.39 | 4.1.1.726 | 不含 TM2420、TM2431 | TM2431 取决于能力返回；TM2429、TM2430 虽也在现代组名单中，仍优先走 P58/P59 |

按原厂 `PerformanceModeMapping.GetVisibleModes` 的顺序，取首个命中的组。现代能力指 `is_support_longbatterylife_and_intelligent` 返回支持。

| 机型或能力 | 额定交流电 | 非额定交流电 | 电池 |
| --- | --- | --- | --- |
| TM2429、TM2430 | 静谧、智能、极速 | 静谧、智能、极速 | 省电、智能、极速 |
| TM2409、TM2411、TM2424–TM2428、对应版本的 TM2431，或有现代能力 | 静谧、智能、狂暴 | 省电、智能、极速 | 省电、智能、极速 |
| TM2420、TM2421 | 静谧、均衡、极速 | 省电、均衡、极速 | 省电、均衡、极速 |
| TM2422、TM2423 | 静谧、智能、极速 | 省电、智能、极速 | 省电、智能、极速 |
| TM2417 | 静谧、均衡、极速 | 静谧、均衡、极速 | 静谧、均衡、极速 |
| 其余已识别型号 | 静谧、均衡、极速、狂暴 | 静谧、均衡、极速、狂暴 | 静谧、均衡、极速、狂暴 |

- 显示狂暴不表示可切入。只有选项受额定供电影响的组才在接电读档时查询适配器；任何组切入狂暴前都要通过 `get_workLoad_mode_decepticon_enable` 预检。
- `get_first_set_powersave` 返回 0 时先确认，取消或倒计时结束不切档。写入前重新读取状态，写入后核对实际档位。`get_workLoad_mode` 只接受 0、1、2、3、10、11，未知编码不用于切档或同步互联节能。
- 供电来源变化或 Windows 恢复时刷新可见的硬件页和控制中心总览。未接入原厂 `register_workLoad_mode_change` 回调，不能保证其他程序切档后立即刷新。独立部署未接管依赖原版进程的 Fn+K。

两版原包已做隔离提取、补装及档位模拟。匹配矩阵不代表小米真机验收；[TM2420 的切档记录](https://github.com/xiaobaiwud12/HyperFluent/issues/2)来自贡献者。反馈时请注明原包版本、TM 型号、部署方式、设备服务状态、供电条件和切换前后读数，不要附序列号。

## 其他小米硬件功能的差异

对照 6.0.2.47 的 `dist/static/js/main.js`，以下原厂接口不能由现有功能替代。是否支持还需逐机型验证。

| 现有功能 | 尚未接入的原厂能力 |
| --- | --- |
| [电脑信息](../desktop/ComputerInfo.cs)读取满充容量与循环次数 | 健康状态 `get_battery_health_status`、充电保护 `get_charging_protect` 与阈值 `get_charging_threshold` |
| 内屏亮度使用 Windows WMI | AI 亮度能力 `is_support_ai_brightness` 及开关 `get_aibrightness_state` |
| 妙享桌面的跨设备输入 | 本机触控板手势 `get_touchpad_gestures_mode`、按压灵敏度 `get_touchpad_pressing_sensitivity` |

## 验收清单

| 场景 | 记录 |
| --- | --- |
| 不匹配机型 | 不显示该插件，不向对应设备写入。 |
| 匹配但组件缺失或调用失败 | 能识别不可用原因，其他插件仍能显示。 |
| 交流电、电池及切换瞬间 | 选项与实际供电一致，切换后拒绝失效的目标。 |
| 主窗口和托盘往返 | 记录机型、服务版本、初值、请求值、实际读回、另一入口刷新值。 |
| 恢复和发布 | 恢复初值，复核相关电源计划和亮度。用解压版检查插件和依赖是否随包交付。 |
