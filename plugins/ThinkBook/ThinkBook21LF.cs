using Microsoft.Win32;

namespace HyperFluent.ThinkBook;

internal static class ThinkBook21LF
{
    public static bool IsMatch()
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        return bios?.GetValue("SystemManufacturer") is "LENOVO" && bios.GetValue("SystemProductName") is "21LF";
    }
}
