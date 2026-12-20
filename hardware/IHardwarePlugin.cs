namespace HyperFluent.Hardware;

public sealed record HardwareOption(int Value, string Label);

public sealed record HardwareState(int Current, IReadOnlyList<HardwareOption> Choices)
{
    public string Label => Choices.FirstOrDefault(option => option.Value == Current)?.Label ?? $"当前值 {Current}";
}

public interface IHardwarePlugin
{
    string Name { get; }
    string Provider { get; }
    bool ShowInOverview => true;
    Task<HardwareState?> ReadAsync();
    Task SetAsync(int value);
}
