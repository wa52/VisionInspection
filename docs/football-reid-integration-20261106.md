# 足球身份模型接入记录

## 已核实的模型契约

Roboflow官方Re-ID模型目录提供`osnet_x1_0_soccernet`，训练域为SoccerNet训练裁剪。不是MSMT17行人权重，也不能用其训练域说明替代本项目录像评测。

- [官方模型目录源码](https://github.com/roboflow/re-ID/blob/main/src/reid/catalog.py)
- [官方预处理源码](https://github.com/roboflow/re-ID/blob/main/src/reid/preprocessing.py)
- 权重：`https://storage.googleapis.com/com-roboflow-marketing/trackers/trackers_reid_finetuned_encoders/reid_soccernet_osnet_x1_0/weights.safetensors`
- 默认预处理：RGB，256高×128宽，双线性拉伸，除255后按ImageNet mean=[0.485,0.456,0.406]、std=[0.229,0.224,0.225]归一化。外观距离计算前需要L2归一化。
- 官方代码标明Apache-2.0；模型训练数据用途限制仍需单独核查，不能据代码许可证直接宣布可商业部署。

## 已完成的接入（足球插件1.6.0）

- 独立C# ONNX会话：OSNet足球ReID、ResNet34号码可读性、SoccerNet微调PARSeq。支持CPU/DirectML，批量最多32人；模型目录用平台已有浏览器选择，不改主程序UI。
- 外观仅从足够大、未明显截断及未明显重叠的当前检测框提取，归一化512维；历史特征保留有时限。恢复同时通过角色、球队色度、运动范围、余弦距离和双向歧义门槛，不发布预测框冒充实测框。
- 号码先通过可读性0.9，再读上身区域；只接受一至两位数字及EOS、字符概率至少0.9。至少三次采样、75%一致才发布JerseyNumber；已确认轨迹号码冲突可拒绝恢复，单帧猜测不能正向认定身份。
- 参数保存/加载沿用方案协议，默认全部关闭。启用而缺模型、输入/输出协议不符或无效输出时节点明确失败，模型切换与Dispose释放会话。
- 只更改Modules/Football、相关测试和文档；未改工业YOLO、通用ByteTrack、SDK或主程序EXE/DLL。

## 模型、许可和导出验证

号码来自[Koshkina/Elder作者仓库](https://github.com/mkoshkina/jersey-number-pipeline)，固定提交`007d54e5530a66616ed5081ca35e0028b36aadb5`。该作品为CC BY-NC 3.0，**仅用于本次非商业研究验证，不随工业插件分发，不代表已获商业使用授权**。模型目录留在`D:\codex\football-node-qa\reid_models`。

作者提供[SoccerNet PARSeq权重](https://drive.google.com/file/d/1uRln22tlhneVt3P6MePmVxBWSLMsL3bm/view)及[SoccerNet可读性权重](https://drive.google.com/file/d/18HAuZbge3z8TSfRiX_FzsnKgiBs-RRNw/view)。可读性实际为ResNet34，不按函数默认值误用ResNet18。PARSeq保留作者AR+1次精炼，显式最大两位数关闭早停以导出固定三步输出；95字符表不强制改成纯数字，后处理会拒绝字母，避免强迫网络猜数字。

导出脚本：`D:\codex\football-node-qa\export_identity_models.py`、`export_jersey_models.py`。环境为独立`.venv-reid`，无全局安装。旧checkpoint始终使用weights_only=True，只允许已审查的单个SWALR属性映射为None并丢弃训练状态，没有使用weights_only=False。

| ONNX | 输入/输出（N为batch） | PyTorch/ORT最大绝对误差 | SHA256 |
| --- | --- | ---: | --- |
| reid.onnx | N×3×256×128 / N×512 | 3.39e-5 | 3f8967b0d790f6f6b97cb761751ada5a97280928fa0ded65c6947041df4cc568 |
| jersey.onnx | N×3×32×128 / N×3×95 | 6.68e-6 | bcc8b9322f354d55c4b6e21abadd833d79f4933993955d86718bf254a749fd4c |
| legibility.onnx | N×3×256×256 / N×1 | 3.35e-8 | 884acc0ad85387f2b7247c8486c42a3c8449b95bde991b4c5db2d5ede645f5a3 |

随机输入batch=2与batch=1均对照通过；额外以真实球员裁剪验证C#/Python归一化特征一致，以及C#实际号码推理/解码与Python候选一致。候选一致性不是号码正确率标注。C#使用OpenCV双线性拉伸；原作者训练PIL预处理可能有插值/抗锯齿差别，本轮没有把转换后模型的基准成绩宣称为作者原成绩。

## 真实录像三组对比

固定原1920×1080/25FPS片段帧100至749、完全相同的缓存检测；只改身份开关。原始框、类别和置信度保真断言逐帧通过。没有新增检测框来掩饰身份问题。

| 条件 | 球员累计ID（不含裁判） | 外观恢复事件 | 有效embedding | 号码高置信采样 | 平均/P95跟踪耗时 |
| --- | ---: | ---: | ---: | ---: | --- |
| 关闭 | 69 | 0 | 0 | 0 | 8.12/10.37ms |
| ReID | 69 | 54 | 12531 | 0 | 76.03/117.02ms |
| ReID+号码 | 69 | 54 | 12531 | 10 | 88.12/144.41ms |

耗时不含视频解码、检测、GUI和首帧模型初始化。身份模型本身已经超过25FPS的40ms预算，**不是实时生产达标**。54是算法恢复事件，不是54次人工确认正确恢复。没有完整身份真值，不能发布IDF1/HOTA或“换号减少百分比”。累计球员ID没有减少；先前报告78包含裁判，不能与本表69直接比较。

号码10次读数未形成任何满足三次/75%的一致轨迹号，确认数为0。不能把这段远景素材中的号码识别宣称为成功识别全队号码；正面、遮挡和极低像素号码继续显示未确认。现有裁剪是矩形上身近似，尚未接入姿态关键点裁剪，是与论文完整流程的重要差别。

### 受控缺检：真实像素、人工确认的位置锚点

选定红衣球员，首帧中心约(627,722)，200帧中心约(797,637)。用位置确定对应的参考轨迹，不写死历史ID；仅从检测包删除该目标，视频像素不动，其他球员保留。删除数量有精确断言。此测试模拟检测缺失，不是自然遮挡准确率。

| 删除区间 | 关闭 | ReID | ReID+号码 |
| --- | --- | --- | --- |
| 130至160，共31帧 | 9→31，未恢复 | 9→31，未恢复 | 9→31，未恢复 |
| 130至180，共51帧 | 9→34，未恢复 | 9→35，未恢复 | 9→35，未恢复 |

**本轮没有解决该真实球员的长缺检换号。**诊断第一帧重现时，正确历史目标代价约0.2256，但另一同队候选约0.2372，差距不足0.08，所以拒绝强行续号。实际尝试了间隔采样多视角图库，正确目标代价下降到0.1643，但另一候选也下降到0.1946，仍无法区分，且产生更多短身份；该实验已撤回，未放宽阈值刷恢复率。

合成用例中的可区分特征可以跨12帧恢复同队两人，完全相同的特征仍拒绝合并；这是接口/安全规则验证，不能替代上述真实失败结果。当前应继续引入可靠姿态/部位特征、号码可读性/空间定位及带身份真值的训练/验证，而非继续降低相似度门槛。

## 复现与回归

- `D:\codex\football-node-qa\reid_comparison\full650\summary.json`及三个mode JSON：自然录像三组对照。
- `dropout_corrected/dropout_summary.json`：51帧有效缺检；`dropout31/dropout_summary.json`：31帧缺检。旧dropout目录误用历史编号，未完整删除目标，已作废，不计入结论。
- `input_diagnostics.json`：真实号码裁剪推理诊断；三模型目录中的`export_validation.json`保存数值误差和哈希。
- `FootballIdentityTests`覆盖启用缺模型报错、同队外观恢复、完全相同外观拒绝、过期身份、号码一致性/冲突、非法号码解码、真实C#/Python特征/号码协议、三组回放与缺检；真实模型测试依赖`VISION_IDENTITY_AUDIT`，未配置时只执行普通回归，不能算真实模型验收。
- 足球独立构建通过，完整串行回归568项通过；真实模型专项与录像对照另外实际执行。主程序及工业源文件需在交付前再次核对哈希。
- 可直接打开独立研究方案：`D:\codex\football-node-qa\reid_comparison\football_reid_recipe.json`。旧方案未覆盖、未自动启用身份模型。

## 实际界面与交付检查

原程序加载足球插件1.6.0，研究方案实际启用ReID和号码两组ONNX模型，从100帧运行至749帧，EOF自动停止并保留最后结果。最后节点输出包含`reid_state=已启用ONNX外观特征`、`jersey_state=可读性筛选 + PARSeq + 跨帧投票`，确认号码0；没有把候选作为确定号码展示。

参数窗口实查：目录浏览图标、CPU/DirectML下拉、保留帧数、号码开关与采样间隔自动出现；滚动到底可达，没有新增重复操作入口。沿用主程序图标和中文延迟提示策略，未改提示时间。常用1508×894尺寸下，新参数区域协调性/层次/排版/组件/空间/交互/完成度各4/5；这是参数区域局部检查，不是全软件商业品质认证。未做全套多DPI和最小窗口验收；既有图像叠加在人员密集处仍拥挤，未改工业共用标注布局。

完成后重新打开原`football_optimized_recipe.json`，没有保存实验参数，关闭程序并确认窗口消失。旧足球DLL备份在`D:\codex\node-debug-backups\football-reid_20261106\deployed_1.5`。完整回归568项通过，之后新增的模型开关/含空格目录/采样参数JSON往返测试单独通过；没有把模型未配置时的跳过式返回算作真实视频准确率测试。
