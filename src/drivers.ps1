$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$action = $env:HF_PAD_ACTION
$source = $env:HF_PAD_SOURCE
$packageOnly = $env:HF_PAD_GROUP -in 'cast-drivers','camera-drivers'
if ($env:HF_PAD_GROUP -eq 'camera-drivers') {
    $owner = 'HKLM:\SOFTWARE\HyperFluent\CameraDrivers-' + $env:HF_RUNTIME_VERSION
    $folders = [ordered]@{ VirtualCamera='Camera' }
    $deviceIds = @('Xiaomi\VirtualCamera')
} elseif ($env:HF_PAD_GROUP -eq 'cast-drivers') {
    $owner = 'HKLM:\SOFTWARE\HyperFluent\CastDrivers-' + $env:HF_RUNTIME_VERSION
    $folders = [ordered]@{ VirtualDisplayDriver='Display'; VirtualAudio='Audio' }
    $deviceIds = 'Xiaomi\VirtualDisplayDriver','VirtualDisplayDriver','Xiaomi\VirtualAudio'
} elseif ($env:HF_PAD_GROUP -eq 'pad-drivers') {
    $owner = 'HKLM:\SOFTWARE\HyperFluent\PadDrivers-' + $env:HF_RUNTIME_VERSION
    $folders = [ordered]@{ XiaomiBusEnumerator='Bus'; VirtualHID='HID' }
} else { throw 'Unknown driver group.' }
$busId = 'Root\XiaomiBusEnumerator'
$hidId = 'Xiaomi\VirtualHID'
if (!$packageOnly) { $deviceIds = @($hidId) }
$pnp = Join-Path ([Environment]::SystemDirectory) 'pnputil.exe'

Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
using System.Text;
public static class PadSetup {
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupGetInfPublishedName(string path, StringBuilder name, int size, out int required);
}
'@

function Get-PadPackages {
    $store = Join-Path ([Environment]::SystemDirectory) 'DriverStore\FileRepository'
    foreach ($service in $folders.Keys) {
        foreach ($directory in Get-ChildItem -LiteralPath $store -Directory -Filter "$service.inf_*") {
            $path = Join-Path $directory.FullName "$service.inf"
            $published = [Text.StringBuilder]::new(260)
            $required = 0
            if (![PadSetup]::SetupGetInfPublishedName($path, $published, $published.Capacity, [ref]$required)) {
                throw [ComponentModel.Win32Exception]::new([Runtime.InteropServices.Marshal]::GetLastWin32Error())
            }
            $name = [IO.Path]::GetFileName($published.ToString())
            if ($name -notmatch '^oem\d+\.inf$') { throw "Unexpected published INF: $name" }
            [pscustomobject]@{ Name=$name; Service=$service; Package=$directory.Name; Directory=$directory.FullName }
        }
    }
}

function Get-PadDevices {
    Get-CimInstance Win32_PnPEntity -Property DeviceID,HardwareID,Service,ConfigManagerErrorCode |
        Where-Object {
            if ($packageOnly) { $_.HardwareID | Where-Object { $_ -in $deviceIds } }
            else { $_.HardwareID -contains $busId }
        }
}

function Get-PadState {
    $packages = @(Get-PadPackages)
    $devices = @(Get-PadDevices)
    if (!(Test-Path -LiteralPath $owner)) {
        if ($packages.Count -or $devices.Count) { return 'external' }
        $services = foreach ($service in $folders.Keys) {
            $key = "HKLM:\SYSTEM\CurrentControlSet\Services\$service"
            if (Test-Path -LiteralPath $key) { Get-Item -LiteralPath $key }
        }
        if ($services | Where-Object { $_.GetValue('DeleteFlag') -eq 1 }) { return 'pending' }
        if ($services) { return 'external' }
        return 'missing'
    }
    $record = Get-Item -LiteralPath $owner
    $allowed = @('Managed') + $folders.Keys
    if (!$packageOnly) { $allowed += 'Instance' }
    if ($record.GetValue('Managed') -ne '1' -or $record.SubKeyCount -or
        ($record.GetValueNames() | Where-Object { $_ -notin $allowed })) { return 'changed' }
    foreach ($package in $packages) {
        if ($record.GetValue($package.Service) -ne "$($package.Name)|$($package.Package)") { return 'changed' }
    }
    if ($packageOnly) {
        if ($devices.Count) { return 'in-use' }
        if ($packages.Count -eq $folders.Count) { return 'installed' }
        return 'partial'
    }
    $bus = $devices
    if ($bus.Count -gt 1 -or ($bus.Count -and ($bus[0].DeviceID -ne $record.GetValue('Instance') -or
        $bus[0].Service -ne 'XiaomiBusEnumerator'))) { return 'changed' }
    if ($bus.Count) {
        $bound = Get-PnpDeviceProperty -InstanceId $bus[0].DeviceID -KeyName DEVPKEY_Device_DriverInfPath
        if ($bound.Data -ne ($packages | Where-Object Service -eq 'XiaomiBusEnumerator').Name) { return 'changed' }
    }
    if ($bus.Count -eq 1 -and $bus[0].ConfigManagerErrorCode -eq 0 -and
        $packages.Service -contains 'XiaomiBusEnumerator' -and $packages.Service -contains 'VirtualHID') { return 'installed' }
    return 'partial'
}

$script:restartRequired = $false
function Invoke-PadTool([string]$program, [string[]]$parameters) {
    $output = & $program @parameters
    $restartCode = if ($program -eq $pnp) { 3010 } else { 1 }
    if ($LASTEXITCODE -eq $restartCode) {
        $script:restartRequired = $true
        return
    }
    if ($LASTEXITCODE -ne 0) { throw "Driver operation failed ($LASTEXITCODE) $output" }
}

$state = Get-PadState
if ($action -eq 'status') { $state; return }
if (Get-Process -Name XiaomiPCManager,MiSmartShareHost -ErrorAction SilentlyContinue) {
    throw 'Close XiaomiPCManager and MiSmartShareHost first.'
}
if (Test-Path -Path "$env:ProgramFiles\MI\XiaomiPCManager\*\XiaomiPCManager.exe") {
    throw 'An official installation is present.'
}
if ($action -eq 'install') {
    if ($state -ne 'missing') { throw "Existing driver state: $state" }
    foreach ($service in $folders.Keys) {
        $catalog = "$($folders[$service])\$service.cat"
        $signature = Get-AuthenticodeSignature -LiteralPath "$source\Drivers\$catalog"
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike 'CN=Microsoft Windows Hardware Compatibility Publisher,*') {
            throw "Invalid driver catalog: $catalog"
        }
    }
    if (!(Test-Path 'HKLM:\SOFTWARE\HyperFluent')) { New-Item -Path 'HKLM:\SOFTWARE\HyperFluent' | Out-Null }
    New-Item -Path $owner | Out-Null
    Set-ItemProperty -LiteralPath $owner -Name Managed -Value '1'
    try {
        if ($packageOnly) {
            foreach ($service in $folders.Keys) {
                Invoke-PadTool $pnp @('/add-driver',"$source\Drivers\$($folders[$service])\$service.inf")
            }
        } else {
            Invoke-PadTool "$source\devcon.exe" @('install',"$source\Drivers\Bus\XiaomiBusEnumerator.inf",$busId)
            Invoke-PadTool $pnp @('/add-driver',"$source\Drivers\HID\VirtualHID.inf",'/install')
        }
    } finally {
        if (!$packageOnly) {
            $bus = @(Get-PadDevices)
            if ($bus.Count -eq 1 -and $bus[0].Service -eq 'XiaomiBusEnumerator') {
                Set-ItemProperty -LiteralPath $owner -Name Instance -Value $bus[0].DeviceID
            }
        }
        foreach ($package in Get-PadPackages) {
            $folder = $folders[$package.Service]
            $binary = if ($package.Service -eq 'VirtualDisplayDriver') { 'dll' } else { 'sys' }
            $files = foreach ($extension in 'inf','cat',$binary) { "$($package.Service).$extension" }
            if ($package.Service -eq 'VirtualCamera') { $files += 'VirtualCameraMft0.dll' }
            foreach ($file in $files) {
                $original = [IO.File]::ReadAllBytes("$source\Drivers\$folder\$file")
                $installed = [IO.File]::ReadAllBytes("$($package.Directory)\$file")
                if (![Linq.Enumerable]::SequenceEqual($original,$installed)) { throw "Unexpected driver file: $file" }
            }
            Set-ItemProperty -LiteralPath $owner -Name $package.Service -Value "$($package.Name)|$($package.Package)"
        }
    }
    $state = Get-PadState
    if ($state -ne 'installed') { throw "Driver installation incomplete: $state" }
    if ($script:restartRequired) { 'pending' } else { $state }
    return
}
if ($action -ne 'remove' -or $state -notin 'installed','partial') { throw "Cannot remove driver state: $state" }
$bus = @(Get-PadDevices)
if ($packageOnly -and $bus.Count) { throw 'A matching virtual device is present.' }
if (!$packageOnly -and $bus.Count) {
    $children = Get-PnpDeviceProperty -InstanceId $bus[0].DeviceID -KeyName DEVPKEY_Device_Children
    foreach ($child in $children.Data) {
        $ids = Get-PnpDeviceProperty -InstanceId $child -KeyName DEVPKEY_Device_HardwareIds
        if ($ids.Data -notcontains $hidId) { throw 'The virtual bus has other devices.' }
    }
}
$busKey = 'HKLM:\SOFTWARE\HyperFluent\PadDrivers-' + $env:HF_RUNTIME_VERSION
if (Test-Path -LiteralPath $busKey) {
    $record = Get-Item -LiteralPath $busKey
    $instance = $record.GetValue('Instance')
    if ($instance -and $record.GetValue('Managed') -eq '1') {
        $packages = @(Get-PadPackages)
        foreach ($device in Get-PnpDevice) {
            $hardwareId = $device.HardwareID | Where-Object { $_ -in $deviceIds } | Select-Object -First 1
            if (!$hardwareId) { continue }
            $driver = [IO.Path]::GetFileName($hardwareId)
            if ($device.Service -ne $driver -and !($driver -eq 'VirtualDisplayDriver' -and $device.Service -eq 'WUDFRd')) { continue }
            $parent = Get-PnpDeviceProperty -InstanceId $device.InstanceId -KeyName DEVPKEY_Device_Parent
            if ($parent.Data -ne $instance) { continue }
            if ($packageOnly -and $device.Present) { throw 'A matching virtual device is present.' }
            $inf = Get-PnpDeviceProperty -InstanceId $device.InstanceId -KeyName DEVPKEY_Device_DriverInfPath
            $package = $packages | Where-Object Service -eq $driver
            if (!$package -or $inf.Data -ne $package.Name) { throw 'Virtual device driver identity changed.' }
            Invoke-PadTool $pnp @('/remove-device',$device.InstanceId)
        }
    }
}
if (!$packageOnly -and $bus.Count) {
    Invoke-PadTool $pnp @('/remove-device',$bus[0].DeviceID)
}
foreach ($package in Get-PadPackages) {
    if ((Get-Item -LiteralPath $owner).GetValue($package.Service) -ne "$($package.Name)|$($package.Package)") {
        throw 'Driver package identity changed.'
    }
    Invoke-PadTool $pnp @('/delete-driver',$package.Name)
}
if ((Get-PadDevices) -or (Get-PadPackages)) { throw 'Driver removal incomplete.' }
Remove-Item -LiteralPath $owner
$state = Get-PadState
if ($script:restartRequired -and $state -eq 'missing') { 'pending' } else { $state }
