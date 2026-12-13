using VisionInspection.Detection;
using VisionInspection.Models;
using VisionInspection.Plugins;

namespace VisionInspection.Modules.Football;

public sealed class FootballModule : INodePlugin
{
    public static bool Contains(string type) => type is "FootballDetection" or "FootballTracking" or "FootballEvents" or "FootballAnalysis" or "FootballMultiCamera" or "FootballCameraBatch";
    public string Id => "vision.football";
    public IReadOnlyList<PluginNodeDescriptor> Nodes { get; } =
    [
        new() { TypeId = "FootballDetection", Name = "足球目标检测（球员/裁判/足球）", Category = "足球分析", Order = 0,
            Help = "检测球员、门将、裁判和足球候选；人员与足球阈值独立，可选原分辨率定期分块找球（增加耗时与误候选），默认快速模式；不参与工业缺陷判定。", IsModel = true, ExecutionStatusOnly = true,
            Create = (name, init) => new FootballDetectionNode(name, init) },
        new() { TypeId = "FootballTracking", Name = "足球多目标跟踪", Category = "足球分析", Order = 1,
            Help = "人员与足球独立ByteTrack关联；可选ONNX足球ReID、可读性筛选及号码跨帧投票，默认关闭。歧义不强行续号，仅输出实测框；号码研究权重需单独核查非商业许可，不承诺长遮挡恢复。", PreferPreview = true, ExecutionStatusOnly = true,
            Create = (name, init) => new FootballTrackingNode(name, init) },
        new() { TypeId = "FootballEvents", Name = "足球事件候选", Category = "足球分析", Order = 2, PreferPreview = true, ExecutionStatusOnly = true,
            Help = "固定机位下手绘球门线，识别二维整框越线候选；不直接计为正式进球。", Create = (name, init) => new FootballEventNode(name, init),
            CreateEditor = context => FootballSetupWindow.Tool("Region", "手绘球门线及场内方向，设置候选计入球队",
                () => context.ShowWindow(new GoalLineSetupWindow(context.Node, context.Image, context.ApplyParameter))) },
        new() { TypeId = "FootballAnalysis", Name = "足球分析统计", Category = "足球分析", Order = 3, ResultPriority = 10,
            Help = "球队取色、场内筛选、球场标定与比赛统计；未确认指标不补造数值。", PreferPreview = true, ExecutionStatusOnly = true,
            Create = (name, init) => new FootballAnalysisNode(name, init),
            CreateEditor = FootballOverlayControls.Create,
            CreateResultView = values => values.ContainsKey("match_metrics_json") ? new FootballResultView(values) : null },
        new() { TypeId = "FootballMultiCamera", Name = "足球多机位去重", Category = "足球分析", Order = 4,
            Help = "试验性同步机位脚点关联及足球三角测量；保留机位来源，歧义单独输出，不限制人数或足球数量。结果是候选数，未通过产线或比赛准确度验收。图像尺寸与方向须符合标定。预览为首个机位原图，融合结果见数值输出。", ExecutionStatusOnly = true,
            Create = (name, init) => new FootballMultiCameraNode(name, init) },
        new() { TypeId = "FootballCameraBatch", Name = "足球多机位并行检测", Category = "足球分析", Order = 5,
            Help = "独立足球模型和跟踪状态，受控并行处理2至6路同步图像，再进行几何去重。CPU/DirectML可选；结果仍为实验候选，非正式人数。模型实例占用随机位增加。", ExecutionStatusOnly = true,
            Create = (name, init) => new FootballCameraBatchNode(name, init) }
    ];
}
