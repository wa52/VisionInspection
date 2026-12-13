# DLL 节点插件 SDK 1

## 工程边界

- `VisionInspection.Sdk.dll`：原有节点/结果/图像上下文、Recipe 数据契约、插件描述和可选初始化接口；共享UI图标及1500ms提示策略。
- `VisionInspection.Runtime.dll`：领域无关的检测框后处理、ByteTrack实现。足球与工业使用同一共享契约，不复制出两套类型。
- `VisionInspection.Football.dll`：足球检测、跟踪、统计、手绘场角、球队取色、事件确认和结果表。只引用SDK、通用运行库及ONNX依赖，不引用主程序。
- 主程序不引用足球程序集；仅宿主加载器、通用参数编辑和可选UI扩展。构建工程会打包附带插件，但不是运行时静态引用。

原 `YOLO`、工业ROI与OK/NG逻辑保留；`YoloNode.cs` 不因插件化修改。已有 `FootballDetection` / `FootballTracking` / `FootballAnalysis` Type ID 保持不变。

## 插件目录

目录以正在运行的exe为基准，不是工作目录：

```text
VisionInspection.exe
VisionInspection.Sdk.dll
VisionInspection.Runtime.dll
plugins/
  football/
    plugin.json
    VisionInspection.Football.dll
    VisionInspection.Football.deps.json
```

模型和视频保留在方案路径，不放在插件代码目录。插件描述：

```json
{
  "id": "vision.football",
  "name": "足球分析",
  "version": "1.0.0",
  "sdkApiVersion": 1,
  "entryAssembly": "VisionInspection.Football.dll",
  "entryType": "VisionInspection.Modules.Football.FootballModule"
}
```

`entryAssembly`只能是同目录DLL文件名，拒绝路径穿越。API版本不兼容、同名节点、重复插件ID、损坏DLL或入口异常时记录具体路径并拒绝对应插件，不覆盖工业节点。

启动时自动扫描。新增/替换插件后，停止执行，在“添加模块”菜单底部使用一次“重载插件”，不需要重启或重新编译主程序。第一版不自动监视文件变化，避免模型运行中意外替换。

重载会关闭插件设置窗口，释放空闲流水线和调试缓存，再重新扫描。方案节点、来源引用、参数不会改写。运行中和模型准备中禁止重载。加载使用独立可回收AssemblyLoadContext和临时影子副本，不锁定发布目录DLL；旧运行实例释放后才申请卸载，其余托管引用回收由GC完成。

插件缺失时保留原Type ID、名称和参数，节点标红并报“插件缺失”，不自动替换为工业YOLO。恢复插件并重载后可继续使用原方案。

## 开发节点

创建 `net8.0-windows` 类库，WPF扩展启用 `UseWPF`。引用已发布的 `VisionInspection.Sdk.dll`，算法需要时另引用 `VisionInspection.Runtime.dll`。不引用 `VisionInspection.dll`。参考 `VisionInspection.Tests/PluginFixtures/` 的独立SDK示例。

实现 `INodePlugin`，提供唯一 `Id` 和 `PluginNodeDescriptor[]`。每个描述提供 `TypeId/Name/Category/Icon/Help/Create`，由主程序自动生成节点分组和普通参数面板。

节点实现 `IModelNode`（Name/Type/Enabled/ParamDefs/Params/SetParam/Run/Dispose）。可选 `IPluginRuntime.Initialize(context)` 用于加载模型、获取方案基准目录和日志。参数仍使用原 `ParamDef`；图像用共享 `Mat`，结果用共享 `NodeResult`，不能传递另一插件的内部类。

需要手绘或特殊结果界面时，可通过描述的 `CreateEditor`、`CreateResultView` 返回WPF控件。编辑上下文提供当前节点、上游图像快照、参数回写、受宿主管理的窗口打开入口，不访问MainWindow。普通插件无需写UI。

`IsModel`决定工业路由阶段；`PreferPreview`决定默认输出预览；`ExecutionStatusOnly`表示执行状态而非工业合格判定；`Order/ResultPriority`控制显示顺序。不要用执行成功掩盖工业NG。

节点拥有其创建的模型、Mat与资源。`Run`返回的OutputImage移交宿主；不释放借用的上游图像。执行异常会附带插件ID、节点名、类型、manifest路径后交由流水线定位；释放异常记录日志并继续回收其他节点。

## 构建与部署

```powershell
dotnet build Modules/Football/VisionInspection.Football.csproj
dotnet build VisionInspection.csproj
```

单独构建足球工程不构建主程序。把更新的足球DLL、deps.json和plugin.json复制到exe旁的 `plugins/football/`，停止执行后重载即可。共享SDK/运行库是平台依赖，不能给插件附带不同版本覆盖宿主。当前OpenCvSharp、ByteTrack及ONNX Runtime依赖版本按工程锁定；共享程序集由默认加载上下文提供，其他私有托管依赖由插件目录解析。

首次从单体版升级需一起更新主程序、SDK、共享运行库和附带插件。完成这次升级后，再新增符合SDK的节点不需要修改主程序。

## 安全与限制

这是可信代码插件机制，不是安全沙箱或独立进程。仅加载可信DLL。可隔离常规托管加载/初始化/执行/释放异常，无法保证拦截原生库崩溃、无限循环、内存耗尽或恶意代码。未实现自动目录监视、插件签名、NuGet SDK发布和原生依赖的任意版本热替换。影子缓存位于系统临时目录 `VisionInspection/plugin-cache`，GC卸载后仍可能保留副本，可在程序退出后清理。

## 2026-10-26 验证记录

- 源码工作副本与实际桌面项目均完成全量504项测试，真实四类别足球模型、两类别模型及MP4通过环境变量提供。
- 实际桌面项目首轮为503通过、1个既有测量耗时断言失败；该用例单独复测通过，随后全量504项通过。保留为环境负载敏感项，不修改其阈值。
- 插件专项覆盖SDK独立程序集、主程序不引用足球DLL、新SDK插件自动发现、参数元数据、影子副本覆盖、旧实例存活重载、SDK版本拒绝、缺失/损坏/路径穿越入口、重复类型拒绝、执行异常路径定位、释放异常和模型准备期禁止重载。
- Release发布目录已检查，包含主exe、SDK、通用库及 `plugins/football/` 的DLL/描述/deps文件。初次NoBuild发布因Release尚未构建失败，随后正常Release发布通过。
- 桌面项目已更新，备份在 `D:\codex\node-debug-backups\dll-plugins_20261026_130208`。工业YoloNode源文件SHA256仍为 `3A3C0D6357729582C7D92ACE4C8558841D77B29FC1A24FB96CD1C677DB1DF51B`。
- 实际启动后可访问性状态确认原方案及足球节点名称已从DLL描述加载。但屏幕出现testhost的Windows防火墙安全提示，阻挡后续视觉和交互验收；未操作安全提示、未开放公网权限。
- 尚未完成本轮DLL版的真实结果截图、插件设置窗口、UI重载/缺失恢复及最小尺寸复查，视觉评分暂不做。需用户手动取消系统安全提示后继续，不能将此前源码模块版截图当成本轮DLL版验收。
