param([Parameter(Mandatory)][string]$Database)

$ErrorActionPreference = 'Stop'
$installer = New-Object -ComObject WindowsInstaller.Installer
$package = $installer.OpenDatabase((Resolve-Path -LiteralPath $Database).Path, 1)
$files = $package.OpenView('SELECT File, FileName, Language FROM File')
$files.Execute()
while ($row = $files.Fetch()) {
    $name = $row.StringData(2).Split('|')[-1]
    $language = $row.StringData(3)
    if (($name -in 'Microsoft.UI.Xaml.dll', 'Microsoft.UI.Xaml.Phone.dll' -and $language.Length -gt 20) -or
        ($name -in 'Microsoft.UI.Xaml.dll.mui', 'Microsoft.UI.Xaml.Phone.dll.mui' -and $language -in '1152', '1153', '1169')) {
        $row.StringData(3) = '0'
        $files.Modify(2, $row)
        Write-Host "WinUI: $name MSI File.Language -> 0"
    }
}
$files.Close()
$package.Commit()
