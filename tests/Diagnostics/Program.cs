using HyperFluent.Desktop;

var sensitive = new[] { @"C:\Users\private-user\secret", "private@example.test", "10.1.2.3",
    "fe80::a", "serial-xyz", "PRIVATE-PC", "clipboard.example", "TM2420\nprivate", "![a](https://bad.example)" };
DiagnosticReport New(string? mode, string? model) =>
    new(new Version(1, 2, 3), true, new Version(10, 0, 26100), false, mode,
        RuntimeProfile.Primary.Version, true, false, false, model);
foreach (string secret in sensitive)
{
    var report = New(secret, secret);
    report.Service(secret, secret);
    report.Service("MiService", secret);
    report.Driver("camera-drivers", secret);
    report.Plugin(false, secret, false, true);
    report.Error("操作", DiagnosticReport.Describe(new IOException(secret)));
    var launch = new RuntimeOperationException(["deploy-account", secret], 1, secret);
    if (!launch.Message.Contains(secret)) throw new InvalidOperationException("Missing local failure detail");
    report.Error("账号", DiagnosticReport.Describe(launch));
    if (!report.Markdown().Contains("提取并验证小米账号组件 · 退出码 1")) throw new InvalidOperationException("Missing account stage");
    if (report.Markdown().Contains(secret) || !report.Markdown().Contains("未能完整检查"))
        throw new InvalidDataException("Unsafe diagnostic output or false negative restart status");
}
var known = New("独立部署", "TM2420");
known.Error("登录", DiagnosticReport.Describe(new RuntimeOperationException(["services", "start", "MiService"], 1, "private")));
if (!known.Markdown().Contains("登记并启动小米账号服务 · 退出码 1") || known.Markdown().Contains("private"))
    throw new InvalidOperationException("Account service status");
known.Service("MiService", "external");
known.Service("MAFSvr", "running");
known.Driver("pad-drivers", "pending");
known.Plugin(true, "0.1.0", true, false);
known.Error("选择文件", DiagnosticReport.Describe(new UnauthorizedAccessException("private")));
foreach (var expected in new[] { "独立部署", "TM2420", "外部", "托管 · running", "待重启：是", "0.1.0", "权限不足", "0x80070005" })
    if (!known.Markdown().Contains(expected)) throw new InvalidDataException($"Missing {expected}");
Console.WriteLine($"PASS diagnostics: {sensitive.Length} private inputs, ownership, restart and error details");
