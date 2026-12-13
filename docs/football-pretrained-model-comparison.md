# 足球预训练模型对比

## 范围

本轮未训练模型、未更改平台算法或界面。直接使用第三方 ONNX，通过现有 `VideoSource -> YOLO` 执行150个相同抽样帧；另用 `VideoSource -> YOLO -> MultiObjectTracking` 验证四类模型配方可执行。

## 模型来源与许可记录

| 项目 | 既有两类模型 | 四类候选 |
| --- | --- | --- |
| 发布者 | lukasiktar11 | MemryX FootballCV 官方示例 |
| 来源 | https://huggingface.co/lukasiktar11/football-player-detector | https://github.com/memryx/MemryX_eXamples/tree/release/video_inference/football_cv |
| 下载 | 仓库 `best.onnx` | https://developer.memryx.com/example_files/2p2/footballcv_v8s_640_640_3_model_onnx.zip |
| ONNX元数据 | YOLO26s, end2end=True | Ultralytics v8.2.75标准检测输出 |
| 输入 / 输出 | [1,3,640,640] / [1,300,6] | [1,3,640,640] / [1,8,8400] |
| 类别（按ID） | ball, player | ball, goalkeeper, player, referee |
| 许可 | 模型元数据 AGPL-3.0 | 模型元数据及示例说明 AGPL-3.0 |
| SHA256 | 42B55D638A2D0F6253260E026311B4F6F5FBC373EF17EEBF7E0E3ACBB5B49C2F | 369D9ED0A0A89443E69CC721DB8E635B1102E4A2A9619E53C485238441D6BA4F |

四类候选的来源说明称YOLOv8s，但权重元数据没有明确模型规模字段；本轮不根据文件名断言其架构规模。类别表来自实际ONNX元数据，没有猜测类别顺序。仅加载ONNX，没有运行第三方PyTorch pickle或示例安装脚本。许可记录仅用于技术选型，商业分发前仍需确认适用条件。

## 测试条件

- 同一台机器、ONNX Runtime CPU、同一平台后处理，各模型顺序执行，未并行争用CPU。
- 视频为上一轮 `0bfacc_0.mp4`，1920x1080、25 FPS、750帧。视频SHA256：43D342C78FBB40E522F48AB378FBEE83B5B880D35C056836E0D493EC2B15EE51。
- 完全相同的150帧：0,5,10,...,745；运行时断言帧序列一致且正常到达EOF。
- 全场ROI、置信度0.25、640x640输入；标准YOLO输出按类NMS=0.45，YOLO26端到端输出按其契约不二次NMS。
- 不含跟踪，避免关联算法干扰检测对比；关闭检测裁图，仅记录逐帧JSON与3张预览。
- 总速度包含视频解码和跳帧、模型执行、结果记录及预览输出，不含模型初始化及GUI；稳态中位/P95排除第一帧。它是抽样处理速度，不能直接与上一轮逐帧750帧且含跟踪的9.45 FPS等同。

## 观察结果（无人工真值）

| 指标 | 两类YOLO26 | 四类候选 |
| --- | --- | --- |
| 样本数 | 150 | 150 |
| 总耗时 | 14.95s | 27.72s |
| 抽样处理速度 | 10.04 FPS | 5.41 FPS |
| 稳态中位 / P95 | 95.28 / 113.77ms | 182.23 / 199.53ms |
| 含足球检出的帧数 | 31 | 26 |
| player总检出数 | 3417 | 2927 |
| goalkeeper / referee总检出数 | 不提供独立类别 | 34 / 423 |

四类模型提供角色区分，但当前样本上更慢，且未显示更多足球检出帧。类别体系不同，player数量不宜直接作优劣判断。没有逐帧真值，所有检出数均不是召回率、精确率或准确率；更多检出也可能包含误检。检查了第100帧两模型实际输出，均有足球框，四类模型输出了独立裁判框；这不替代完整标注验收。

## 数据集授权状态与下一步

SoccerTrack v2的目录元数据可读取，但实际请求 `resolve/v1.2/mot/117092.txt` 返回401；尚未获得或下载其视频/标注，不绕过访问条件。用户需在 https://huggingface.co/datasets/atomscott/soccertrack-v2 登录并接受访问条件，或提供已授权下载的本地配套片段及标注。无需在聊天中发送令牌。

拿到数据后先核对帧号/分辨率/类别与标注版本，再评估球员Precision/Recall、IDF1/HOTA。v2的插值球轨迹不能替代逐帧球像素真值来计算足球漏检率。当前两模型主要面向转播画面，不能将本结果直接推断到4K/8K固定全景/鱼眼视角。

## 本地产物

- `runs/football_model_comparison/memryx/`：四类ONNX与classes.txt。
- `runs/football_model_comparison/four_class_recipe.json`：可直接由平台打开的三节点配方，使用相对路径引用上一轮视频。
- `runs/football_model_comparison/compare_20261025_073916/`：逐帧JSON、原始报告、对照预览。
- 复现工具：`D:\codex\football-node-qa\Comparison.cs`，参数 `--compare`；生成配方并单帧执行检查：`--comparison-recipe`。

模型、视频和运行结果均在git忽略的runs目录，不推送这些素材；不修改原配方和原模型，不改变桌面入口。未进行新的软件界面验收，本轮展示图为算法输出图而非软件窗口截图。
