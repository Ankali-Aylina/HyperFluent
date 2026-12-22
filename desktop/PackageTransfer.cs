namespace HyperFluent.Desktop;

internal static class PackageTransfer
{
    private const long SizeLimit = 2L * 1024 * 1024 * 1024;

    internal static async Task CopyPackage(Stream input, Stream output, long? length, string label,
        IProgress<(string Label, int? Percent)> progress, CancellationToken token)
    {
        if (length is <= 0 or > SizeLimit) throw new InvalidDataException("安装包不能为空或超过 2 GiB。");
        var buffer = new byte[131072];
        long written = 0;
        int? previous = -1;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) != 0)
        {
            written += count;
            if (written > SizeLimit || written > length) throw new InvalidDataException("安装包超过允许的大小。");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            int? percent = (int?)(written * 100 / length);
            if (percent != previous) progress.Report((label, percent));
            previous = percent;
        }
        if (length.HasValue && written != length) throw new InvalidDataException("安装包不完整，请重新获取。");
    }
}
