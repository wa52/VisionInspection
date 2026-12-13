using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection;
using VisionInspection.Models;

namespace VisionInspection.Plugins;

public sealed record PluginDiagnostic(string ManifestPath, string Message, bool Loaded);
public sealed record PluginRegistration(PluginNodeDescriptor Descriptor, string PluginId, string Version, string ManifestPath);

public sealed class PluginCatalog : IDisposable
{
    public static PluginCatalog Default { get; } = new();
    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "plugins");
    private readonly object _gate = new();
    private Dictionary<string, (LoadedPlugin Plugin, PluginRegistration Registration)> _nodes = new(StringComparer.Ordinal);
    private List<LoadedPlugin> _plugins = [];
    private IReadOnlyList<PluginDiagnostic> _diagnostics = [];
    private bool _disposed;
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get { lock (_gate) return _diagnostics.ToArray(); } }
    public IReadOnlyList<PluginRegistration> Registrations { get { lock (_gate) return _nodes.Values.Select(v => v.Registration).ToArray(); } }
    public PluginRegistration? Find(string type) { lock (_gate) return _nodes.GetValueOrDefault(type).Registration; }

    public void Reload(string directory, IEnumerable<string>? reservedTypes = null, Action<string>? log = null)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var next = new Dictionary<string, (LoadedPlugin, PluginRegistration)>(StringComparer.Ordinal);
            var plugins = new List<LoadedPlugin>();
            var diagnostics = new List<PluginDiagnostic>();
            var reserved = new HashSet<string>(reservedTypes ?? [], StringComparer.Ordinal);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (Directory.Exists(directory))
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
                foreach (var path in Directory.EnumerateFiles(directory, "plugin.json", options).OrderBy(p => p, StringComparer.Ordinal))
                {
                    PluginLoadContext? context = null;
                    try
                    {
                        var info = new FileInfo(path);
                        if (info.Length > 65536) throw new InvalidDataException("插件描述文件超过64KB。");
                        var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                            ?? throw new InvalidDataException("插件描述为空。");
                        if (manifest.SdkApiVersion != 1) throw new InvalidDataException($"SDK API版本不兼容: {manifest.SdkApiVersion}，平台支持1。");
                        if (string.IsNullOrWhiteSpace(manifest.Id) || manifest.Id.Length > 100 || !Version.TryParse(manifest.Version, out _))
                            throw new InvalidDataException("插件id或版本无效。");
                        if (ids.Contains(manifest.Id)) throw new InvalidDataException($"重复插件id: {manifest.Id}");
                        if (string.IsNullOrWhiteSpace(manifest.EntryAssembly) || Path.GetFileName(manifest.EntryAssembly) != manifest.EntryAssembly
                            || !manifest.EntryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(manifest.EntryType))
                            throw new InvalidDataException("entryAssembly需要当前目录中的DLL文件名，entryType不能为空。");
                        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
                        if (!File.Exists(Path.Combine(folder, manifest.EntryAssembly))) throw new FileNotFoundException("插件入口DLL缺失。");
                        var shadow = ShadowCopy(folder);
                        context = new PluginLoadContext(Path.Combine(shadow, manifest.EntryAssembly));
                        var assembly = context.LoadFromAssemblyPath(Path.Combine(shadow, manifest.EntryAssembly));
                        var plugin = Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!) as INodePlugin
                            ?? throw new InvalidDataException("插件入口必须实现SDK的INodePlugin。");
                        if (plugin.Id != manifest.Id) throw new InvalidDataException("插件入口id与plugin.json不一致。");
                        var descriptors = plugin.Nodes.ToArray();
                        if (descriptors.Length == 0 || descriptors.Length > 256) throw new InvalidDataException("插件节点数必须为1至256。");
                        var own = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var descriptor in descriptors)
                        {
                            if (descriptor == null || string.IsNullOrWhiteSpace(descriptor.TypeId) || string.IsNullOrWhiteSpace(descriptor.Name)
                                || string.IsNullOrWhiteSpace(descriptor.Category) || descriptor.Create == null) throw new InvalidDataException("节点描述缺少类型、名称、分类或工厂。");
                            if (reserved.Contains(descriptor.TypeId) || next.ContainsKey(descriptor.TypeId) || !own.Add(descriptor.TypeId))
                                throw new InvalidDataException($"节点类型冲突，拒绝整个插件: {descriptor.TypeId}");
                        }
                        var loaded = new LoadedPlugin(context); context = null;
                        foreach (var descriptor in descriptors)
                            next.Add(descriptor.TypeId, (loaded, new(descriptor, manifest.Id, manifest.Version, path)));
                        plugins.Add(loaded); ids.Add(manifest.Id);
                        diagnostics.Add(new(path, $"已加载 {manifest.Id} {manifest.Version}，{descriptors.Length} 个节点", true));
                    }
                    catch (Exception ex)
                    {
                        context?.Unload();
                        diagnostics.Add(new(path, $"加载失败: {ex.GetBaseException().Message}", false));
                    }
                }
            }
            var old = _plugins;
            _plugins = plugins; _nodes = next; _diagnostics = diagnostics;
            foreach (var plugin in old) plugin.Retire();
            foreach (var diagnostic in diagnostics) log?.Invoke($"[插件] {diagnostic.ManifestPath}: {diagnostic.Message}");
        }
    }

    public IModelNode? Create(string type, string name, Dictionary<string, string>? parameters = null)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_nodes.TryGetValue(type, out var entry)) return null;
            entry.Plugin.Acquire();
            IModelNode? node = null;
            try
            {
                node = entry.Registration.Descriptor.Create(name, parameters == null ? null : new(parameters));
                if (node == null || node.Type != type) throw new InvalidDataException($"插件工厂返回的节点类型不匹配: {type}");
                return new PluginNode(node, entry.Registration, entry.Plugin.Release);
            }
            catch { try { node?.Dispose(); } finally { entry.Plugin.Release(); } throw; }
        }
    }

    private static string ShadowCopy(string source)
    {
        var root = Path.Combine(Path.GetTempPath(), "VisionInspection", "plugin-cache");
        var target = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(source, "*", options))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
        return target;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true; _nodes.Clear();
            foreach (var plugin in _plugins) plugin.Retire();
            _plugins.Clear();
        }
    }

    private sealed class Manifest
    {
        public string Id { get; set; } = "";
        public string Version { get; set; } = "";
        public int SdkApiVersion { get; set; }
        public string EntryAssembly { get; set; } = "";
        public string EntryType { get; set; } = "";
    }
    private sealed class LoadedPlugin(PluginLoadContext context)
    {
        private readonly object _gate = new();
        private int _instances;
        private bool _retired, _unloaded;
        public void Acquire() { lock (_gate) { if (_retired) throw new InvalidOperationException("插件正在卸载。"); _instances++; } }
        public void Release() { lock (_gate) { _instances--; TryUnload(); } }
        public void Retire() { lock (_gate) { _retired = true; TryUnload(); } }
        private void TryUnload() { if (_retired && _instances == 0 && !_unloaded) { _unloaded = true; context.Unload(); } }
    }

    private sealed class PluginLoadContext(string assemblyPath) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(assemblyPath);
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is "VisionInspection.Sdk" or "VisionInspection.Runtime" or "OpenCvSharp" or "ByteTrack" or "Microsoft.ML.OnnxRuntime")
            {
                var shared = Default.LoadFromAssemblyName(name);
                if (name.Version?.Major != shared.GetName().Version?.Major) throw new FileLoadException($"共享程序集版本不兼容: {name.Name}");
                return shared;
            }
            var path = _resolver.ResolveAssemblyToPath(name);
            return path == null ? null : LoadFromAssemblyPath(path);
        }
        protected override nint LoadUnmanagedDll(string name)
        {
            var path = _resolver.ResolveUnmanagedDllToPath(name);
            return path == null ? 0 : LoadUnmanagedDllFromPath(path);
        }
    }
}

public sealed class PluginNode : IModelNode, IPluginRuntime
{
    private readonly IModelNode _inner;
    private Action? _release;
    internal PluginNode(IModelNode inner, PluginRegistration registration, Action release) { _inner = inner; Registration = registration; _release = release; }
    public PluginRegistration Registration { get; }
    public string Name { get => _inner.Name; set => _inner.Name = value; }
    public string Type => _inner.Type;
    public bool Enabled { get => _inner.Enabled; set => _inner.Enabled = value; }
    public IReadOnlyList<ParamDef> ParamDefs => _inner.ParamDefs;
    public IReadOnlyDictionary<string, string> Params => _inner.Params;
    private Exception Failure(string stage, Exception ex) => new InvalidOperationException(
        $"插件 {Registration.PluginId} / 节点 {Name} ({Type}) / {stage}: {ex.GetBaseException().Message} [路径: {Registration.ManifestPath}]", ex);
    public void Initialize(PluginInitializationContext context)
    {
        try { if (_inner is IPluginRuntime runtime) runtime.Initialize(context); }
        catch (Exception ex) { throw Failure("初始化", ex); }
    }
    public void SetParam(string key, string value)
    {
        try { _inner.SetParam(key, value); }
        catch (Exception ex) { throw Failure("参数 " + key, ex); }
    }
    public NodeResult Run(Mat bgr, PipelineRunContext ctx)
    {
        try { return _inner.Run(bgr, ctx); }
        catch (Exception ex) { throw Failure("执行", ex); }
    }
    public void Dispose()
    {
        var release = Interlocked.Exchange(ref _release, null);
        if (release == null) return;
        try { _inner.Dispose(); }
        catch (Exception ex) { Services.AppLog.Error($"插件释放失败: {Registration.PluginId} / {Name} / {Registration.ManifestPath}", ex); }
        finally { release(); }
    }
}
