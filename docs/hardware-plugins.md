# 适配硬件插件

一个插件负责一项控制。主窗口「性能与硬件」和托盘共用同一组实例，界面由 [HardwareControls.cs](../desktop/HardwareControls.cs) 生成。0.5.0 采用编译期注册，直接复制 DLL 到安装目录不会加载插件。

## 从 21LF 示例开始

1. 参考 [ThinkBook 工程](../plugins/ThinkBook/HyperFluent.ThinkBook.csproj)，在 `plugins/<厂商>/` 新建 `net10.0-windows` 类库，引用 `../../hardware/HyperFluent.Hardware.csproj`。只引入本机接口需要的依赖。
2. 实现 [IHardwarePlugin](../hardware/IHardwarePlugin.cs)。参照 [ThinkBookModes.cs](../plugins/ThinkBook/ThinkBookModes.cs) 将识别、读取、写入留在插件内。避免把厂商分支写入两套 UI。
3. 在 [桌面工程](../desktop/HyperFluent.Desktop.csproj) 添加 `ProjectReference`。在 [MainWindow 构造函数](../desktop/MainWindow.xaml.cs) 的 `hardware` 数组加入实例。多插件可以同时适用，同一硬件的档位控制应按机型互斥。
4. 执行 `dotnet build desktop/HyperFluent.Desktop.csproj -c Debug`。用主窗口和 `--control-center` 验证同一硬件，再按下表保存结果。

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
- [XiaomiModes](../desktop/XiaomiModes.cs) 从 BIOS 提取 TM 型号，经已验证的原厂业务宿主读取供电和性能能力。新型号应独立核对可用档位。此实现仍待小米电脑实测。
- [PanelBrightness](../desktop/PanelBrightness.cs) 仅控制唯一活动内屏。按 WMI 提供的亮度级别生成列表，写入方法可能没有返回对象，结果以重新查询为准。
- 阻塞调用移出 UI 线程。跨进程调用沿用宿主校验和超时。不要擅自提权、改 BIOS、改启动类型或切换 Windows 电源计划。

## 验收清单

| 场景 | 记录 |
| --- | --- |
| 不匹配机型 | 不显示该插件，不向对应设备写入。 |
| 匹配但组件缺失或调用失败 | 能识别不可用原因，其他插件仍能显示。 |
| 交流电、电池及切换瞬间 | 选项与实际供电一致，切换后拒绝失效的目标。 |
| 主窗口和托盘往返 | 记录机型、服务版本、初值、请求值、实际读回、另一入口刷新值。 |
| 恢复和发布 | 恢复初值，复核相关电源计划和亮度。用解压版检查插件和依赖是否随包交付。 |
