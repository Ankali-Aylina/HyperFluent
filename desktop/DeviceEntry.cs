using System.Text.Json;

namespace HyperFluent.Desktop;

internal sealed class DeviceEntry(JsonElement data)
{
    internal string? Find(params string[] fields)
    {
        foreach (var field in fields)
            if (data.TryGetProperty(field, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number
                && !string.IsNullOrWhiteSpace(value.ToString()))
                return value.ToString();
        return null;
    }

    internal bool IsEarphone => Find("deviceType") == "5" || string.Equals(Find("source"), "earphone", StringComparison.OrdinalIgnoreCase);
    internal int? EarphoneId => IsEarphone && int.TryParse(Find("localId", "deviceId", "id"), out int id) && id > 0 ? id : null;
    internal string Id => Find("deviceId", "id", "idhash", "idHash", "devId") ??
        (EarphoneId is int local ? $"earphone_{local}" : throw new InvalidDataException("设备缺少标识。"));
    internal IEnumerable<string> Aliases => new[] { Id, Find("id"), Find("idhash", "idHash"), Find("devId") }.OfType<string>();
    internal string BatteryId => Find("idhash", "idHash") ?? Id;
    internal string? PinId { get; private set; }
    internal bool Offline { get; private init; }
    internal string Kind => IsEarphone ? "耳机" : Find("deviceType") switch { "1" => "手机", "2" => "平板", "4" => "电视", _ => "互联设备" };
    internal string Icon => IsEarphone ? "headphones" : Find("deviceType") switch { "1" => "phone", "2" => "tablet", "4" => "tv", _ => "devices" };
    internal bool TelevisionConnected => Find("deviceType") == "4" &&
        (data.TryGetProperty("connectedDevice", out var connected) && connected.ValueKind == JsonValueKind.True ||
         int.TryParse(Find("connectStatus"), out int status) && status != 0);
    internal int? TelevisionMode => !TelevisionConnected ? null : Find("currentMode", "current_mode") switch
    {
        "0" or "mirror" or "Mirror" => 0,
        "1" or "extend" or "Extend" => 1,
        "2" or "window-only" or "windowOnly" or "WindowOnly" => 2,
        _ => null
    };

    internal static JsonElement MatchConnections(JsonElement connections, JsonElement catalog)
    {
        var known = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in catalog.EnumerateArray())
            foreach (string alias in new DeviceEntry(item).Aliases) known[alias] = item;
        return JsonSerializer.SerializeToElement(connections.EnumerateArray().Select(connection =>
        {
            string id = new DeviceEntry(connection).Id;
            return known.GetValueOrDefault(id, connection);
        }));
    }

    internal bool Has(string feature, int? number = null)
    {
        bool Matches(JsonElement value) => value.ToString() == feature || number.HasValue && value.ToString() == number.ToString();
        foreach (string field in new[] { "displayedFeatures", "features" })
        {
            if (!data.TryGetProperty(field, out var features)) continue;
            if (features.ValueKind == JsonValueKind.Object)
            {
                if (features.TryGetProperty(feature, out var value)) return value.ValueKind == JsonValueKind.True;
            }
            else if (features.ValueKind == JsonValueKind.Array ? features.EnumerateArray().Any(Matches) : Matches(features))
                return true;
        }
        return false;
    }

    internal static string? AccountId(JsonElement pins) =>
        pins.TryGetProperty("currentAccountId", out var current) ? current.ToString() : null;

    internal static List<DeviceEntry> Merge(JsonElement devices, JsonElement? snapshot)
    {
        var available = devices.EnumerateArray().Select(item => new DeviceEntry(item)).ToList();
        if (snapshot is not { } pins || AccountId(pins) is not { Length: > 0 } current) return available;
        var account = pins.GetProperty("accounts").EnumerateArray().FirstOrDefault(item =>
            item.GetProperty("accountId").ToString() == current);
        if (account.ValueKind == JsonValueKind.Undefined) return available;

        var byId = new Dictionary<string, DeviceEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in available)
            foreach (string alias in device.Aliases) byId[alias] = device;
        var ordered = new List<DeviceEntry>();
        foreach (var pin in account.GetProperty("devices").EnumerateArray())
        {
            string id = pin.GetProperty("deviceId").ToString();
            if (!byId.TryGetValue(id, out var device)) device = new DeviceEntry(pin) { Offline = true };
            if (device.PinId != null) continue;
            device.PinId = id;
            ordered.Add(device);
        }
        ordered.AddRange(available.Where(device => device.PinId == null));
        return ordered;
    }
}
