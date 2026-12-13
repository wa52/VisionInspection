using System.IO;

namespace VisionInspection.Detection;

public sealed partial class Pipeline
{
    private sealed record DebugSnapshot(NodeResult Result, PoseCorrection? Pose);
    private readonly Dictionary<string, DebugSnapshot> _debugCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _debugCacheGate = new();

    private static NodeResult CloneDebugResult(NodeResult source)
    {
        var copy = new NodeResult
        {
            Decision = source.Decision,
            Error = source.Error,
            OutputImage = source.OutputImage?.Clone(),
            HeatMap = source.HeatMap == null ? null : (float[,])source.HeatMap.Clone(),
            Threshold = source.Threshold
        };
        foreach (var (key, value) in source.Values) copy.Values[key] = value;
        copy.Annotations.AddRange(source.Annotations);
        return copy;
    }

    private void CacheDebug(string name, NodeResult result, PoseCorrection? pose)
    {
        lock (_debugCacheGate)
        {
            if (_debugCache.Remove(name, out var old)) old.Result.OutputImage?.Dispose();
            if (result.Decision != "ERROR" && result.Values.GetValueOrDefault("eof") != "true")
                _debugCache[name] = new(CloneDebugResult(result), pose);
        }
    }

    internal void InvalidateDebugFrom(string name)
    {
        lock (_debugCacheGate)
        {
            var index = _nodes.FindIndex(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
            foreach (var node in _nodes.Skip(Math.Max(0, index)))
                if (_debugCache.Remove(node.Name, out var cached)) cached.Result.OutputImage?.Dispose();
        }
    }

    private void ClearDebugCache()
    {
        lock (_debugCacheGate)
        {
            foreach (var snapshot in _debugCache.Values) snapshot.Result.OutputImage?.Dispose();
            _debugCache.Clear();
        }
    }

    private IEnumerable<string> DebugDependencies(IModelNode node)
    {
        foreach (var def in node.ParamDefs.Where(d => d.Kind == "nodesource"))
            if (node.Params.TryGetValue(def.Key, out var name) && !string.IsNullOrWhiteSpace(name) && name != "@input") yield return name;
        if (node is DecisionNode decision)
            foreach (var condition in decision.Rules.SelectMany(r => r.Conditions)) yield return condition.Node;
        if (node is OverlayDisplayNode)
            foreach (var name in OverlayDisplayNode.ParseNodeNames(node.Params.GetValueOrDefault("overlay_nodes"))) yield return name;
        foreach (var pose in _nodes.TakeWhile(n => n != node).OfType<PositionCorrectionNode>())
            if (pose.TargetNodes.Contains(node.Name, StringComparer.OrdinalIgnoreCase)) yield return pose.Name;
    }

    private HashSet<string> PrepareDebug(string target, PipelineRunContext ctx, PipelineResult result)
    {
        lock (_debugCacheGate)
        {
            var execute = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Visit(string name, int before)
            {
                var index = _nodes.FindIndex(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
                if (index < 0 || index >= before) throw new InvalidDataException($"节点来源不存在或不是上游: {name}");
                var node = _nodes[index];
                if (!node.Enabled) throw new InvalidDataException($"节点未启用: {name}");
                var isTarget = string.Equals(name, target, StringComparison.OrdinalIgnoreCase);
                if (!isTarget && _debugCache.ContainsKey(name)) { cached.Add(name); return; }
                if (!isTarget && node is CameraIoNode or SendDataNode or ReceiveDataNode or SaveImageNode)
                    throw new InvalidDataException($"上游 {name} 有外部副作用，请先明确单独执行该节点");
                if (!execute.Add(name)) return;
                foreach (var dependency in DebugDependencies(node).Distinct(StringComparer.OrdinalIgnoreCase)) Visit(dependency, index);
            }
            Visit(target, _nodes.Count);
            foreach (var node in _nodes.Where(n => cached.Contains(n.Name)))
            {
                var snapshot = _debugCache[node.Name];
                var copy = CloneDebugResult(snapshot.Result);
                ctx.Results[node.Name] = copy;
                if (copy.OutputImage != null) ctx.Images[node.Name] = copy.OutputImage;
                if (snapshot.Pose != null) ctx.PoseCorrection = snapshot.Pose;
                if (node is DecisionNode) ctx.DecisionResult = copy;
                result.NodeValues[node.Name] = new(copy.Values);
                result.NodeAnnotations[node.Name] = copy.Annotations;
                _log($"[单节点] {target}: 使用上游缓存 {node.Name}");
            }
            foreach (var name in execute.Where(n => !string.Equals(n, target, StringComparison.OrdinalIgnoreCase)))
                _log($"[单节点] {target}: 自动补跑上游 {name}");
            _log($"[单节点] 执行 {target}，下游不参与本次调试");
            return execute;
        }
    }
}
