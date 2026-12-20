using System.IO.Compression;

namespace HyperFluent.Desktop;

internal static class SendArchive
{
    internal static async Task<string> WriteImageAsync(string name, byte[] png)
    {
        if (name != Path.GetFileName(name) || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new IOException("图片文件名无效。");
        var directory = Directory.CreateTempSubdirectory("HyperFluent-Send-");
        string path = Path.Combine(directory.FullName, name);
        bool complete = false;
        try
        {
            await File.WriteAllBytesAsync(path, png);
            complete = true;
            return path;
        }
        finally
        {
            if (!complete) Remove(path);
        }
    }

    internal static async Task<string> CreateAsync(string[] paths, CancellationToken token)
    {
        string[] sources = paths.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).ToArray();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string source in sources)
        {
            string name = Path.GetFileName(source);
            if (name.Length == 0) throw new IOException("请选取具体文件或文件夹，不能打包整个磁盘。");
            if (!names.Add(name)) throw new IOException($"存在同名项目「{name}」，请改名或分开发送。");
        }
        var directory = Directory.CreateTempSubdirectory("HyperFluent-Send-");
        string archive = Path.Combine(directory.FullName, sources.Length == 1 ? Path.GetFileName(sources[0]) + ".zip" : "小米互传.zip");
        bool complete = false;
        try
        {
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                foreach (string source in sources)
                {
                    if (directory.FullName.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("所选目录包含临时打包目录，请选择下级目录。");
                    await AddAsync(zip, source, Path.GetFileName(source), token);
                }
            }
            token.ThrowIfCancellationRequested();
            complete = true;
            return archive;
        }
        finally
        {
            if (!complete) Remove(archive);
        }
    }

    private static async Task AddAsync(ZipArchive zip, string path, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FileAttributes attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"打包不跟随链接或重解析点：{path}");
        if (attributes.HasFlag(FileAttributes.Directory))
        {
            zip.CreateEntry(name + "/");
            foreach (string child in Directory.EnumerateFileSystemEntries(path))
                await AddAsync(zip, child, name + "/" + Path.GetFileName(child), token);
            return;
        }
        using var source = File.OpenRead(path);
        using var destination = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        await source.CopyToAsync(destination, token);
    }

    internal static void Remove(string archive)
    {
        File.Delete(archive);
        Directory.Delete(Path.GetDirectoryName(archive)!);
    }
}
