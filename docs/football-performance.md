# 足球流程性能与稳定性验收

## 本次范围

优化 YOLO 输入 CHW 批量复制和标准输出张量复制；释放 SessionOptions；新增可选 DirectML 后端、GPU 设备编号和 CPU 线程参数。已有方案仍默认 CPU，不自动改变用户模型、尺寸、阈值或帧间隔。运行中修改会话参数仅标记重建，不释放正在推理的会话。

DirectML 使用 sequential execution 并关闭 memory pattern，遵循 [ONNX Runtime 官方约束](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html)。它仍允许部分算子由 CPU 执行，不应解释为所有算子都在 GPU 上。初始化失败会定位节点并记录异常，不静默伪装成 GPU 成功。多显卡设备编号按 DirectML/DXGI 顺序，不等于 CUDA 编号。

## 固定输入

- 本机 Ryzen 9 8945HX，RTX 5060 Laptop GPU。
- 1920x1080、25 FPS 的 `0bfacc_0.mp4`，源视频共750帧。
- `best.onnx` SHA256: `42B55D638A2D0F6253260E026311B4F6F5FBC373EF17EEBF7E0E3ACBB5B49C2F`。
- 640输入、置信度0.25、全图ROI；视频源 -> YOLO -> ByteTrack -> 足球统计；保留报告落盘与中间结果缓存。
- 预热5帧；120帧对照使用相同的第5至124帧。无降分辨率、跳帧、量化或换模型。

| 配置 | 帧数 | 平均FPS | 流程P95(ms) | 检测节点平均(ms) |
| --- | ---: | ---: | ---: | ---: |
| 修改前CPU | 120 | 8.98 | 140.05 | 83.14 |
| 批量复制CPU | 120 | 12.19 | 86.47 | 55.59 |
| 批量复制CPU 4线程 | 120 | 11.99 | 88.02 | 60.74 |
| DirectML设备0 | 120 | 25.97 | 42.34 | 15.03 |
| DirectML设备0 | 740 | 27.58 | 39.75 | 14.21 |
| DirectML设备0，多次回放 | 3000 | 26.47 | 41.77 | 14.91 |

CPU优化前后120帧检测结果逐帧完全相同。CPU与DirectML对照120帧无检测数量/类别差异；最大置信度差约0.0000485，最大坐标差0.000275像素。相同120帧两后端均49帧检出足球、累计49个跟踪ID；累计ID不是ID切换指标。

740帧测试无执行错误，句柄875至876，私有内存在采样期间约806至865 MiB之间波动，未见持续增长。这是短视频性能回归，不是数小时内存泄漏排除证明。

基准工具位于本机 `D:\codex\football-node-qa`；原始结果在 `runs/football_statistics/performance/<label>/summary.json` 与 `frames.json`。例如：

```powershell
dotnet run --project D:\codex\football-node-qa\FootballNodeQa.csproj -p:CustomAfterMicrosoftCommonTargets=D:\codex\football-node-qa\CameraSdk.targets -- --football-benchmark directml_0 120 DirectML
```

## 使用与限制

目标检测节点参数中选择 `DirectML`、设备编号 `0`、CPU线程 `0`，停止后下一次执行重建会话。旧方案默认CPU，避免在不支持GPU的机器上意外失败。保存方案会持久化这三个配置。

桌面实际工程最终88项针对性回归通过，并显式指定真实ONNX模型，确实执行CPU和DirectML推理，修复旧测试缺失必需ROI导致不执行推理的问题。实际界面已启动并检查新增参数显示和滚动布局；自动化工具对独立参数窗的下拉选择存在焦点限制，未将该交互验收宣称为通过。最小窗口/高DPI及真实相机GPU持续运行尚未复测。

3000帧多次回放约113秒完成，无执行错误。采样内存806至875 MiB，句柄初始875，首次重播后约907至914，后续稳定约909；未观察到每次重播线性增长，但不能排除长期泄漏。基准工具保留逐帧结果也会占用内存。该测试不是数小时现场验收。

本机另附 `runs/football_statistics/football_gpu_recipe.json`，从第0帧开始、DirectML设备0，报告单独写入gpu_reports；不替换原方案，不包含伪造标定。可通过原有打开方案入口加载。

验收分层：引擎吞吐目标为25 FPS且P95不高于40ms；120帧GPU短测P95未通过，740帧通过，3000帧回放P95未通过。因此不能宣布严格稳定标准全部达成。包含WPF预览与日志刷新的端到端显示FPS尚未测量，不把引擎FPS等同于显示FPS。

识别质量尚未达成场景验收：该录像无配套人工真值；远距离足球漏检、遮挡ID切换、球队归属错误仍需独立标注评估。当前视频不是固定全场镜头，不能用伪造四点标定宣布控球/进攻统计准确。进球、红黄牌、角球继续采用确认事件，不冒充完整自动识别。

下一阶段需要固定镜头原始录像与真值，统计球员/足球召回、IDF1/ID切换、球队归属和统计事件误差，并做至少2小时的真实采集、GPU运行、启停和设备断开恢复验收。
