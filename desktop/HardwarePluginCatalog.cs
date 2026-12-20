using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using HyperFluent.Hardware;

namespace HyperFluent.Desktop;

internal sealed class HardwarePluginManifest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("entryAssembly")]
    public string EntryAssembly { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";
}

internal sealed class HardwarePluginRecord
{
    public required HardwarePluginManifest Manifest { get; init; }
    public required string Directory { get; init; }
    public required bool Bundled { get; init; }
    public bool Enabled { get; set; }
    public IHardwarePlugin[] Plugins { get; set; } = [];
    public string? Error { get; set; }
}

internal sealed class HardwarePluginCatalog
{
    private const string Preferences = @"HKEY_CURRENT_USER\Software\HyperFluent";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly List<HardwarePluginRecord> records = [];

    internal static string UserDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HyperFluent", "Plugins");

    internal IReadOnlyList<HardwarePluginRecord> Records => records;

    internal IHardwarePlugin[] Load()
    {
        records.Clear();
        var candidates = new Dictionary<string, (string Directory, bool Bundled)>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { Path.Combine(AppContext.BaseDirectory, "Plugins"), UserDirectory })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                var manifestPath = Path.Combine(directory, "plugin.json");
                if (File.Exists(manifestPath))
                    candidates[Path.GetFileName(directory)] = (directory, string.Equals(root, Path.Combine(AppContext.BaseDirectory, "Plugins"), StringComparison.OrdinalIgnoreCase));
            }
        }

        var loaded = new List<IHardwarePlugin>();
        foreach (var candidate in candidates.Values.OrderBy(item => item.Directory, StringComparer.OrdinalIgnoreCase))
        {
            HardwarePluginRecord record;
            try
            {
                record = ReadRecord(candidate.Directory, candidate.Bundled);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                or InvalidDataException)
            {
                record = new HardwarePluginRecord
                {
                    Manifest = new HardwarePluginManifest
                    {
                        Id = Path.GetFileName(candidate.Directory),
                        Name = Path.GetFileName(candidate.Directory),
                        Version = "未知",
                        Description = "无法读取插件清单"
                    },
                    Directory = candidate.Directory,
                    Bundled = candidate.Bundled,
                    Enabled = false,
                    Error = error.Message
                };
            }
            records.Add(record);
            if (!record.Enabled) continue;
            try
            {
                record.Plugins = LoadAssembly(record);
                loaded.AddRange(record.Plugins);
                if (record.Plugins.Length == 0) record.Error = "插件没有导出 IHardwarePlugin 实现。";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                or BadImageFormatException or FileLoadException or FileNotFoundException or InvalidOperationException
                or ReflectionTypeLoadException)
            {
                record.Error = error.Message;
            }
        }
        return loaded.ToArray();
    }

    internal void SetEnabled(HardwarePluginRecord record, bool enabled)
    {
        record.Enabled = enabled;
        Registry.SetValue(Preferences, $"HardwarePlugin.{record.Manifest.Id}", enabled ? 1 : 0, RegistryValueKind.DWord);
    }

    internal string Import(string source)
    {
        Directory.CreateDirectory(UserDirectory);
        var name = Path.GetFileNameWithoutExtension(source);
        var target = Path.Combine(UserDirectory, name);
        if (Directory.Exists(target)) throw new IOException($"插件目录已存在：{name}");
        Directory.CreateDirectory(target);
        if (string.Equals(Path.GetExtension(source), ".zip", StringComparison.OrdinalIgnoreCase))
            ExtractZip(source, target);
        else if (string.Equals(Path.GetExtension(source), ".dll", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(source, Path.Combine(target, Path.GetFileName(source)));
            var adjacentManifest = Path.Combine(Path.GetDirectoryName(source)!, "plugin.json");
            if (File.Exists(adjacentManifest)) File.Copy(adjacentManifest, Path.Combine(target, "plugin.json"));
            else
            {
                var manifest = new HardwarePluginManifest
                {
                    Id = name,
                    Name = name,
                    Version = "local",
                    EntryAssembly = Path.GetFileName(source),
                    Description = "从本地 DLL 导入的硬件插件"
                };
                File.WriteAllText(Path.Combine(target, "plugin.json"), JsonSerializer.Serialize(manifest, JsonOptions));
            }
        }
        else throw new InvalidOperationException("请选择插件 ZIP 或 DLL 文件。");
        return target;
    }

    private static void ExtractZip(string source, string target)
    {
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(source);
        foreach (var entry in archive.Entries)
        {
            var destination = Path.GetFullPath(Path.Combine(target, entry.FullName));
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("插件压缩包包含越界路径。");
            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destination);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination);
        }
    }

    private static HardwarePluginRecord ReadRecord(string directory, bool bundled)
    {
        var manifest = JsonSerializer.Deserialize<HardwarePluginManifest>(
            File.ReadAllText(Path.Combine(directory, "plugin.json")), JsonOptions)
            ?? throw new InvalidDataException("插件清单为空。");
        if (string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.EntryAssembly))
            throw new InvalidDataException("插件清单缺少 id 或 entryAssembly。");
        var enabled = Registry.GetValue(Preferences, $"HardwarePlugin.{manifest.Id}", null) is not 0;
        return new HardwarePluginRecord { Manifest = manifest, Directory = directory, Bundled = bundled, Enabled = enabled };
    }

    private static IHardwarePlugin[] LoadAssembly(HardwarePluginRecord record)
    {
        var assemblyPath = Path.GetFullPath(Path.Combine(record.Directory, record.Manifest.EntryAssembly));
        var root = Path.GetFullPath(record.Directory) + Path.DirectorySeparatorChar;
        if (!assemblyPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(assemblyPath))
            throw new FileNotFoundException("插件入口程序集不存在。", assemblyPath);
        var assembly = new PluginLoadContext(assemblyPath).LoadFromAssemblyPath(assemblyPath);
        return assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(HyperFluent.Hardware.IHardwarePlugin).IsAssignableFrom(type))
            .Select(type => Activator.CreateInstance(type) as HyperFluent.Hardware.IHardwarePlugin
                ?? throw new InvalidOperationException($"无法创建插件类型 {type.FullName}。"))
            .ToArray();
    }

    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver resolver;

        internal PluginLoadContext(string entryAssembly) : base(isCollectible: false)
        {
            resolver = new AssemblyDependencyResolver(entryAssembly);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == typeof(IHardwarePlugin).Assembly.GetName().Name)
                return typeof(IHardwarePlugin).Assembly;
            if (resolver.ResolveAssemblyToPath(assemblyName) is { } path)
                return LoadFromAssemblyPath(path);
            return null;
        }
    }
}
