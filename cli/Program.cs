using System.Diagnostics;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
var features = new Dictionary<string, (string Name, string[] Components)>
{
    ["midrop"] = ("小米互传", ["transfer", "libeay", "ssleay", "shell"]),
    ["continuity"] = ("互联服务", ["continuity", "rtm"]),
    ["clipboard"] = ("剪贴板", ["clipboard"]),
    ["screen"] = ("跨屏协作", ["screen"]),
    ["subtitle"] = ("字幕转录", ["subtitle"]),
    ["manager"] = ("管家主程序", ["host", "control-center"])
};

var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "hyperfluent-core.exe"))
{
    UseShellExecute = false,
    RedirectStandardOutput = true,
    StandardOutputEncoding = Encoding.UTF8
};
string? output = null;
string[] selected = [];
switch (args)
{
    case ["inspect", var package]:
        start.ArgumentList.Add("inspect");
        start.ArgumentList.Add(package);
        break;
    case ["stage" or "component", var installer, var directory, .. var names] when names.Length > 0:
        output = Path.GetFullPath(directory);
        if (args[0] == "stage")
        {
            foreach (var name in names)
            {
                if (!features.ContainsKey(name))
                {
                    Console.Error.WriteLine($"未知功能 {name}，可选 {string.Join("、", features.Keys)}");
                    return 2;
                }
            }
            selected = names.SelectMany(name => features[name].Components).Distinct().ToArray();
        }
        else
        {
            selected = names.Distinct().ToArray();
        }
        start.ArgumentList.Add("stage");
        start.ArgumentList.Add(installer);
        start.ArgumentList.Add(output);
        foreach (var id in selected)
            start.ArgumentList.Add(id);
        break;
    default:
        Console.WriteLine("""
            HyperFluent  ·  本地安装包诊断
            inspect   <安装包.exe>                      查看签名、版本、归档和组件
            stage     <安装包.exe> <新目录> <功能...>    按功能提取分析样本
            component <安装包.exe> <新目录> <组件...>    只提取指定组件

            使用示例
              HyperFluent inspect .\XiaomiPCManager.exe
              HyperFluent stage .\XiaomiPCManager.exe .\sample midrop continuity
              HyperFluent component .\XiaomiPCManager.exe .\extension shell

            提取结果仅供分析。不会启动安装程序、注册扩展或启停服务。
            """);
        foreach (var (id, feature) in features)
            Console.WriteLine($"  {id,-12} {feature.Name}");
        return args is [] or ["--help"] ? 0 : 2;
}

using var process = Process.Start(start)!;
var json = await process.StandardOutput.ReadToEndAsync();
await process.WaitForExitAsync();
if (process.ExitCode != 0)
    return process.ExitCode;

var report = JsonSerializer.Deserialize<Report>(json, JsonSerializerOptions.Web)!;
Console.WriteLine($"小米电脑管家 {report.Runtime}    {report.Publisher}  ·  签名有效");
Console.WriteLine($"核心 {report.Core}    适配层 {report.Adapter ?? "仅查看清单"}");
if (output is null)
{
    Console.WriteLine($"安装包列出的机型    {string.Join("、", report.Models)}");
    Console.WriteLine($"\n{report.Packages.Length} 个归档，清单共 {report.Packages.Sum(item => item.Files)} 个文件");
    foreach (var item in report.Packages)
        Console.WriteLine($"  {item.Name,-16} {item.Files,5} 项  {item.Bytes,12:N0} 字节");
    if (report.Adapter is null)
        return 0;
    Console.WriteLine("\n可提取的分析样本");
    foreach (var (id, feature) in features)
        Console.WriteLine($"  {id,-12} {feature.Name}    {string.Join(", ", feature.Components)}");
    Console.WriteLine("\n组件与目标路径");
    foreach (var item in report.Components)
        Console.WriteLine($"  {item.Id,-16} {item.Path}");
}
else
{
    Console.WriteLine($"\n已提取并逐项验证签名    {output}");
    foreach (var id in selected)
    {
        var item = report.Components.Single(component => component.Id == id);
        var file = new FileInfo(Path.Combine(output, item.Path));
        Console.WriteLine($"  {file.Length,12:N0} 字节    {item.Path}");
    }
    Console.WriteLine("这些是分析样本，未安装或启动任何组件。");
}
return 0;

record Report(string Runtime, string Publisher, string Core, string? Adapter,
    string[] Models, Package[] Packages, Component[] Components);
record Package(string Name, long Bytes, int Files);
record Component(string Id, string Path);
