$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$prefix = 'HyperFluent.MiDrop.Direct.' + $env:HF_RUNTIME_VERSION
$service = $env:HF_DIRECT_PROGRAM
$shareHost = Join-Path (Split-Path -Parent $service) 'MiSmartShareHost.exe'
$specs = @{
    $prefix = @{Program=$service; Protocol='UDP'; LocalPort='Any'}
    "$prefix.Host" = @{Program=$shareHost; Protocol='UDP'; LocalPort='49152-65535'}
    "$prefix.Data" = @{Program=$shareHost; Protocol='TCP'; LocalPort='49152-65535'}
}
$action = $env:HF_DIRECT_ACTION
$rules = @(Get-NetFirewallRule -PolicyStore PersistentStore -Name 'HyperFluent.MiDrop.Direct.*' | Where-Object { $specs.ContainsKey($_.Name) })
foreach ($rule in $rules) {
    $application = $rule | Get-NetFirewallApplicationFilter
    if ($application.Program -ne $specs[$rule.Name].Program -or $rule.Group -ne 'HyperFluent') {
        throw 'Firewall rule name belongs to another application.'
    }
}
if ($action -eq 'remove') {
    $rules | Remove-NetFirewallRule
    return
}
if ($action -eq 'status' -and !$rules.Count) { 'missing'; return }
$direct = Get-NetAdapter -IncludeHidden | Where-Object InterfaceDescription -like 'Microsoft Wi-Fi Direct Virtual Adapter*'
if ($action -eq 'enable') {
    if ($rules.Count) { throw 'Remove the existing HyperFluent rules first.' }
    if (!$direct) { throw 'No Microsoft Wi-Fi Direct adapter.' }
    $created = @()
    try {
        foreach ($name in $specs.Keys) {
            $spec = $specs[$name]
            $created += New-NetFirewallRule @spec -Name $name -Group 'HyperFluent' -DisplayName $name `
                -InterfaceAlias $direct.Name -RemoteAddress LocalSubnet -Direction Inbound -Action Allow -PolicyStore PersistentStore
        }
    } catch {
        $created | Remove-NetFirewallRule
        throw
    }
    return
}
if (!$direct -or $rules.Count -ne $specs.Count) { 'changed'; return }
foreach ($rule in $rules) {
    $spec = $specs[$rule.Name]
    $port = $rule | Get-NetFirewallPortFilter
    $interfaces = ($rule | Get-NetFirewallInterfaceFilter).InterfaceAlias
    if ($rule.Enabled -ne 'True' -or $rule.Action -ne 'Allow' -or $rule.Direction -ne 'Inbound' `
        -or $port.Protocol -ne $spec.Protocol -or ($port.LocalPort -join ',') -ne $spec.LocalPort `
        -or (($rule | Get-NetFirewallAddressFilter).RemoteAddress -join ',') -ne 'LocalSubnet' `
        -or (Compare-Object @($interfaces) @($direct.Name))) {
        'changed'
        return
    }
}
'enabled'
