$ErrorActionPreference = 'Stop'

$sourcePath = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\drivers.ps1'
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($sourcePath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count) {
    throw "Cannot parse drivers.ps1: $($parseErrors[0].Message)"
}

$statements = @($ast.EndBlock.Statements)

function Get-StatementIndex {
    param([string]$Pattern)
    $indices = @(for ($index = 0; $index -lt $statements.Count; $index++) {
        if ($statements[$index].Extent.Text -match $Pattern) {
            $index
        }
    })
    if ($indices.Count -ne 1) {
        throw "Expected one production statement matching '$Pattern', found $($indices.Count)."
    }
    $indices[0]
}

$configStart = Get-StatementIndex '^\$action = \$env:HF_PAD_ACTION'
$configEnd = Get-StatementIndex '^\$pnp = Join-Path'
$configText = (@($statements[$configStart..$configEnd]) | ForEach-Object { $_.Extent.Text }) -join "`n"

$requiredFunctions = @('Get-PadPackages', 'Get-PadDevices', 'Get-PadState', 'Invoke-PadTool')
$functionTexts = foreach ($functionName in $requiredFunctions) {
    $matches = @($statements |
        Where-Object { $_ -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $_.Name -eq $functionName })
    if ($matches.Count -ne 1) {
        throw "Expected one production function named $functionName, found $($matches.Count)."
    }
    $matches[0].Extent.Text
}

$installIndex = Get-StatementIndex '^if \(\$action -eq ''install''\)'
$removeIndex = Get-StatementIndex '^if \(\$action -ne ''remove'' -or \$state -notin ''installed'',''partial''\)'
$restartText = $statements[(Get-StatementIndex '^\$script:restartRequired = \$false\s*$')].Extent.Text

$configBlock = [scriptblock]::Create($configText)
$functionBlock = [scriptblock]::Create(($functionTexts -join "`n"))
$installBlock = [scriptblock]::Create($statements[$installIndex].Extent.Text)
$removeBlock = [scriptblock]::Create(((@($statements[$removeIndex..($statements.Count - 1)]) |
    ForEach-Object { $_.Extent.Text }) -join "`n"))
$restartBlock = [scriptblock]::Create($restartText)

if ($configText -match 'Add-Type') {
    throw 'The extracted driver configuration unexpectedly contains Add-Type.'
}

$originalEnvironment = @{
    HF_PAD_GROUP = $env:HF_PAD_GROUP
    HF_PAD_ACTION = $env:HF_PAD_ACTION
    HF_PAD_SOURCE = $env:HF_PAD_SOURCE
    HF_RUNTIME_VERSION = $env:HF_RUNTIME_VERSION
}

$script:passed = 0
$script:failures = [System.Collections.Generic.List[string]]::new()

function New-Package {
    param(
        [string]$Service,
        [string]$Name,
        [string]$Package
    )
    [pscustomobject]@{
        Service = $Service
        Name = $Name
        Package = $Package
        Directory = "C:\offline-driver-store\$Package"
    }
}

function New-OwnerRecord {
    param(
        [hashtable]$Values,
        [int]$SubKeyCount = 0
    )
    $record = [pscustomobject]@{
        SubKeyCount = $SubKeyCount
        Values = $Values
    }
    $record | Add-Member ScriptMethod GetValue {
        param($name)
        $this.Values[$name]
    }
    $record | Add-Member ScriptMethod GetValueNames {
        @($this.Values.Keys)
    }
    $record
}

function New-CastOwnerValues {
    param([object[]]$Packages)
    $values = @{ Managed = '1' }
    foreach ($package in $Packages) {
        $values[$package.Service] = "$($package.Name)|$($package.Package)"
    }
    $values
}

function Assert-Equal {
    param(
        [object]$Actual,
        [object]$Expected,
        [string]$Name = 'value'
    )
    if ($Actual -ne $Expected) {
        throw "Expected $Name '$Expected', got '$Actual'."
    }
}

function Assert-True {
    param(
        [bool]$Condition,
        [string]$Message
    )
    if (!$Condition) {
        throw $Message
    }
}

function Assert-Throws {
    param(
        [scriptblock]$Body,
        [string]$Pattern
    )
    try {
        & $Body
    } catch {
        if ($_.Exception.Message -notlike $Pattern) {
            throw "Expected error like '$Pattern', got '$($_.Exception.Message)'."
        }
        return
    }
    throw "Expected error like '$Pattern', but no error was thrown."
}

function Assert-Isolated {
    if ($pnp -ne 'MockPnp') {
        throw "Driver tool path escaped isolation: $pnp"
    }
    if (!(Get-Command -Name MockPnp -CommandType Function -ErrorAction SilentlyContinue)) {
        throw 'Driver tool mock is missing.'
    }
}

function Get-Calls {
    param([string]$Action)
    @($script:pnpCalls | Where-Object { $_.Arguments[0] -eq $Action })
}

function Set-RemovalMocks {
    param(
        [object[]]$Packages,
        [hashtable]$OwnerValues,
        [object[]]$PadDevices = @(),
        [object[]]$AllDevices = @(),
        [hashtable]$Properties = @{},
        [int[]]$ExitCodes = @(),
        [hashtable]$BusValues
    )
    $script:packages = @($Packages)
    $script:devices = @($PadDevices)
    $state = 'installed'
    $script:ownerRecord = New-OwnerRecord $OwnerValues
    $script:ownerExists = $true
    $script:busKey = "HKLM:\SOFTWARE\HyperFluent\PadDrivers-$env:HF_RUNTIME_VERSION"
    $script:busKeyExists = $true
    if ($PSBoundParameters.ContainsKey('BusValues')) {
        $script:padRecord = New-OwnerRecord $BusValues
    } else {
        $script:padRecord = $script:ownerRecord
    }
    $script:allDevices = @($AllDevices)
    $script:properties = $Properties
    foreach ($code in $ExitCodes) {
        $script:exitCodes.Enqueue($code)
    }

    function Test-Path {
        param(
            [string]$LiteralPath,
            [string]$Path
        )
        if ($LiteralPath -eq $owner) {
            return $script:ownerExists
        }
        if ($LiteralPath -eq $script:busKey) {
            return $script:busKeyExists
        }
        return $false
    }
    function Get-Item {
        param([string]$LiteralPath)
        if ($LiteralPath -eq $owner) {
            return $script:ownerRecord
        }
        if ($LiteralPath -eq $script:busKey) {
            return $script:padRecord
        }
        throw "Unexpected Get-Item: $LiteralPath"
    }
    function Get-PnpDevice {
        @($script:allDevices | Where-Object { $script:removedDevices -notcontains $_.InstanceId })
    }
    function Get-PnpDeviceProperty {
        param(
            [string]$InstanceId,
            [string]$KeyName
        )
        $propertyKey = "$InstanceId|$KeyName"
        if (!$script:properties.ContainsKey($propertyKey)) {
            throw "Unexpected property request: $propertyKey"
        }
        [pscustomobject]@{ Data = $script:properties[$propertyKey] }
    }
    function Remove-Item {
        param([string]$LiteralPath)
        if ($LiteralPath -ne $owner) {
            throw "Unexpected Remove-Item: $LiteralPath"
        }
        $script:ownerExists = $false
    }
    function MockPnp {
        $script:pnpCalls.Add([pscustomobject]@{ Arguments = [string[]]$args })
        if ($args[0] -eq '/remove-device') {
            $script:removedDevices.Add([string]$args[1])
        }
        if ($args[0] -eq '/delete-driver') {
            $script:deletedPackages.Add([string]$args[1])
        }
        $exitCode = 0
        if ($script:exitCodes.Count) {
            $exitCode = $script:exitCodes.Dequeue()
        }
        $global:LASTEXITCODE = $exitCode
    }
}

function Invoke-Isolated {
    param(
        [string]$Group,
        [string]$Action,
        [scriptblock]$Body,
        [string]$Runtime = '9.9.9'
    )
    $env:HF_PAD_GROUP = $Group
    $env:HF_PAD_ACTION = $Action
    $env:HF_PAD_SOURCE = 'C:\offline-source'
    $env:HF_RUNTIME_VERSION = $Runtime

    . $configBlock
    . $restartBlock
    . $functionBlock

    $pnp = 'MockPnp'
    $global:LASTEXITCODE = 0
    $script:packages = @()
    $script:devices = @()
    $script:ownerRecord = $null
    $script:ownerExists = $false
    $script:busKey = "HKLM:\SOFTWARE\HyperFluent\PadDrivers-$Runtime"
    $script:busKeyExists = $false
    $script:padRecord = $null
    $script:allDevices = @()
    $script:properties = @{}
    $script:exitCodes = [System.Collections.Generic.Queue[int]]::new()
    $script:pnpCalls = [System.Collections.Generic.List[object]]::new()
    $script:removedDevices = [System.Collections.Generic.List[string]]::new()
    $script:deletedPackages = [System.Collections.Generic.List[string]]::new()

    function Get-PadPackages {
        @($script:packages | Where-Object { $script:deletedPackages -notcontains $_.Name })
    }
    function Get-PadDevices {
        @($script:devices | Where-Object { $script:removedDevices -notcontains $_.DeviceID })
    }
    function Test-Path {
        param(
            [string]$LiteralPath,
            [string]$Path
        )
        throw "Unexpected Test-Path: $LiteralPath $Path"
    }
    function Get-Item {
        param([string]$LiteralPath)
        throw "Unexpected Get-Item: $LiteralPath"
    }
    function Get-PnpDevice {
        throw 'Unexpected Get-PnpDevice.'
    }
    function Get-PnpDeviceProperty {
        param(
            [string]$InstanceId,
            [string]$KeyName
        )
        throw "Unexpected property request: $InstanceId $KeyName"
    }
    function MockPnp {
        throw "Unexpected driver tool call: $($args -join ' ')"
    }

    & $Body
}

function Invoke-Test {
    param(
        [string]$Name,
        [scriptblock]$Body
    )
    try {
        & $Body
        $script:passed++
        Write-Host "PASS $Name"
    } catch {
        $script:failures.Add("$Name`: $($_.Exception.Message)")
        Write-Host "FAIL $Name" -ForegroundColor Red
    }
}

$displayPackage = New-Package 'VirtualDisplayDriver' 'oem10.inf' 'virtualdisplaydriver.inf_amd64_offline'
$audioPackage = New-Package 'VirtualAudio' 'oem11.inf' 'virtualaudio.inf_amd64_offline'

Invoke-Test 'cast state installed' {
    Invoke-Isolated 'cast-drivers' 'status' {
        $script:packages = @($displayPackage, $audioPackage)
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        $script:ownerRecord = New-OwnerRecord $ownerValues
        $script:ownerExists = $true
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $owner
        }
        function Get-Item {
            param([string]$LiteralPath)
            if ($LiteralPath -ne $owner) {
                throw "Unexpected Get-Item: $LiteralPath"
            }
            $script:ownerRecord
        }
        Assert-Equal (Get-PadState) 'installed' 'state'
    }
}

Invoke-Test 'cast state in use' {
    Invoke-Isolated 'cast-drivers' 'status' {
        $script:packages = @($displayPackage, $audioPackage)
        $script:devices = @([pscustomobject]@{ DeviceID = 'DISPLAY-PRESENT' })
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        $script:ownerRecord = New-OwnerRecord $ownerValues
        $script:ownerExists = $true
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $owner
        }
        function Get-Item {
            param([string]$LiteralPath)
            $script:ownerRecord
        }
        Assert-Equal (Get-PadState) 'in-use' 'state'
    }
}

Invoke-Test 'cast state partial' {
    Invoke-Isolated 'cast-drivers' 'status' {
        $script:packages = @($displayPackage)
        $ownerValues = New-CastOwnerValues @($displayPackage)
        $script:ownerRecord = New-OwnerRecord $ownerValues
        $script:ownerExists = $true
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $owner
        }
        function Get-Item {
            param([string]$LiteralPath)
            $script:ownerRecord
        }
        Assert-Equal (Get-PadState) 'partial' 'state'
    }
}

Invoke-Test 'external package without owner is preserved' {
    Invoke-Isolated 'cast-drivers' 'status' {
        $script:packages = @($displayPackage)
        $script:ownerExists = $false
        function Test-Path {
            param([string]$LiteralPath)
            $false
        }
        Assert-Equal (Get-PadState) 'external' 'state'
    }
}

Invoke-Test 'service delete flag reports pending' {
    Invoke-Isolated 'cast-drivers' 'status' {
        $script:ownerExists = $false
        $servicePath = 'HKLM:\SYSTEM\CurrentControlSet\Services\VirtualDisplayDriver'
        $serviceRecord = New-OwnerRecord @{ DeleteFlag = 1 }
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $servicePath
        }
        function Get-Item {
            param([string]$LiteralPath)
            $serviceRecord
        }
        Assert-Equal (Get-PadState) 'pending' 'state'
    }
}

Invoke-Test 'user owner value reports changed' {
    Invoke-Isolated 'cast-drivers' 'status' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        $ownerValues['VendorOwner'] = 'user'
        $script:ownerRecord = New-OwnerRecord $ownerValues
        $script:ownerExists = $true
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $owner
        }
        function Get-Item {
            param([string]$LiteralPath)
            $script:ownerRecord
        }
        Assert-Equal (Get-PadState) 'changed' 'state'
    }
}

Invoke-Test 'user owner subkey reports changed' {
    Invoke-Isolated 'cast-drivers' 'status' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        $script:ownerRecord = New-OwnerRecord $ownerValues 1
        $script:ownerExists = $true
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $owner
        }
        function Get-Item {
            param([string]$LiteralPath)
            $script:ownerRecord
        }
        Assert-Equal (Get-PadState) 'changed' 'state'
    }
}

Invoke-Test 'pad state installed' {
    Invoke-Isolated 'pad-drivers' 'status' {
        $busPackage = New-Package 'XiaomiBusEnumerator' 'oem20.inf' 'xiaomibusenumerator.inf_amd64_offline'
        $hidPackage = New-Package 'VirtualHID' 'oem21.inf' 'virtualhid.inf_amd64_offline'
        $script:packages = @($busPackage, $hidPackage)
        $script:devices = @([pscustomobject]@{
            DeviceID = 'Root\XiaomiBusEnumerator'
            HardwareID = @('Root\XiaomiBusEnumerator')
            Service = 'XiaomiBusEnumerator'
            ConfigManagerErrorCode = 0
        })
        $ownerValues = @{
            Managed = '1'
            XiaomiBusEnumerator = "$($busPackage.Name)|$($busPackage.Package)"
            VirtualHID = "$($hidPackage.Name)|$($hidPackage.Package)"
            Instance = 'Root\XiaomiBusEnumerator'
        }
        $script:ownerRecord = New-OwnerRecord $ownerValues
        $script:ownerExists = $true
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $owner
        }
        function Get-Item {
            param([string]$LiteralPath)
            $script:ownerRecord
        }
        function Get-PnpDeviceProperty {
            param(
                [string]$InstanceId,
                [string]$KeyName
            )
            [pscustomobject]@{ Data = 'oem20.inf' }
        }
        Assert-Equal (Get-PadState) 'installed' 'state'
    }
}

Invoke-Test 'pad state changed on driver inf mismatch' {
    Invoke-Isolated 'pad-drivers' 'status' {
        $busPackage = New-Package 'XiaomiBusEnumerator' 'oem20.inf' 'xiaomibusenumerator.inf_amd64_offline'
        $hidPackage = New-Package 'VirtualHID' 'oem21.inf' 'virtualhid.inf_amd64_offline'
        $script:packages = @($busPackage, $hidPackage)
        $script:devices = @([pscustomobject]@{
            DeviceID = 'Root\XiaomiBusEnumerator'
            HardwareID = @('Root\XiaomiBusEnumerator')
            Service = 'XiaomiBusEnumerator'
            ConfigManagerErrorCode = 0
        })
        $ownerValues = @{
            Managed = '1'
            XiaomiBusEnumerator = "$($busPackage.Name)|$($busPackage.Package)"
            VirtualHID = "$($hidPackage.Name)|$($hidPackage.Package)"
            Instance = 'Root\XiaomiBusEnumerator'
        }
        $script:ownerRecord = New-OwnerRecord $ownerValues
        $script:ownerExists = $true
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $owner
        }
        function Get-Item {
            param([string]$LiteralPath)
            $script:ownerRecord
        }
        function Get-PnpDeviceProperty {
            param(
                [string]$InstanceId,
                [string]$KeyName
            )
            [pscustomobject]@{ Data = 'oem99.inf' }
        }
        Assert-Equal (Get-PadState) 'changed' 'state'
    }
}

Invoke-Test 'install refuses existing state' {
    Invoke-Isolated 'cast-drivers' 'install' {
        $state = 'installed'
        Assert-Throws { & $script:installBlock } 'Existing driver state: installed'
    }
}

Invoke-Test 'remove refuses external state' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $state = 'external'
        Assert-Throws { & $script:removeBlock } 'Cannot remove driver state: external'
    }
}

Invoke-Test 'pnputil restart code records pending' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        function MockPnp {
            $global:LASTEXITCODE = 3010
        }
        Invoke-PadTool $pnp @('/delete-driver', 'oem10.inf')
        Assert-Equal $script:restartRequired $true 'restart flag'
    }
}

Invoke-Test 'devcon restart code records pending' {
    Invoke-Isolated 'pad-drivers' 'remove' {
        function MockDevcon {
            $global:LASTEXITCODE = 1
        }
        Invoke-PadTool 'MockDevcon' @('install', 'offline.inf', 'Root\Offline')
        Assert-Equal $script:restartRequired $true 'restart flag'
    }
}

Invoke-Test 'pnputil failure throws' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        function MockPnp {
            $global:LASTEXITCODE = 5
        }
        Assert-Throws { Invoke-PadTool $pnp @('/delete-driver', 'oem10.inf') } 'Driver operation failed (5)*'
    }
}

Invoke-Test 'offline vendor display WUDFRd is removed' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -AllDevices @([pscustomobject]@{
                HardwareID = @('Xiaomi\VirtualDisplayDriver')
                Service = 'WUDFRd'
                InstanceId = 'DISPLAY-OFFLINE'
                Present = $false
            }) `
            -Properties @{
                'DISPLAY-OFFLINE|DEVPKEY_Device_Parent' = 'ROOT-BUS'
                'DISPLAY-OFFLINE|DEVPKEY_Device_DriverInfPath' = $displayPackage.Name
            } `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        $result = & $script:removeBlock
        Assert-Equal $result 'missing' 'result'
        $removeCalls = @(Get-Calls '/remove-device')
        Assert-Equal $removeCalls.Count 1 'remove count'
        Assert-Equal $removeCalls[0].Arguments[1] 'DISPLAY-OFFLINE' 'removed device'
    }
}

Invoke-Test 'offline generic display WUDFRd is removed' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -AllDevices @([pscustomobject]@{
                HardwareID = @('VirtualDisplayDriver')
                Service = 'WUDFRd'
                InstanceId = 'DISPLAY-GENERIC'
                Present = $false
            }) `
            -Properties @{
                'DISPLAY-GENERIC|DEVPKEY_Device_Parent' = 'ROOT-BUS'
                'DISPLAY-GENERIC|DEVPKEY_Device_DriverInfPath' = $displayPackage.Name
            } `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        $result = & $script:removeBlock
        Assert-Equal $result 'missing' 'result'
        $removeCalls = @(Get-Calls '/remove-device')
        Assert-Equal $removeCalls.Count 1 'remove count'
        Assert-Equal $removeCalls[0].Arguments[1] 'DISPLAY-GENERIC' 'removed device'
    }
}

Invoke-Test 'external service device is preserved' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -AllDevices @(
                [pscustomobject]@{
                    HardwareID = @('Xiaomi\VirtualDisplayDriver')
                    Service = 'OtherVendorService'
                    InstanceId = 'DISPLAY-EXTERNAL'
                    Present = $false
                },
                [pscustomobject]@{
                    HardwareID = @('USB\VID_FFFF')
                    Service = 'OtherVendorService'
                    InstanceId = 'USB-EXTERNAL'
                    Present = $false
                }
            ) `
            -Properties @{} `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        $result = & $script:removeBlock
        Assert-Equal $result 'missing' 'result'
        Assert-Equal @(Get-Calls '/remove-device').Count 0 'remove count'
    }
}

Invoke-Test 'WUDFRd is not accepted for virtual audio' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -AllDevices @([pscustomobject]@{
                HardwareID = @('Xiaomi\VirtualAudio')
                Service = 'WUDFRd'
                InstanceId = 'AUDIO-EXTERNAL'
                Present = $false
            }) `
            -Properties @{} `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        $result = & $script:removeBlock
        Assert-Equal $result 'missing' 'result'
        Assert-Equal @(Get-Calls '/remove-device').Count 0 'remove count'
    }
}

Invoke-Test 'device with another parent is preserved' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -AllDevices @([pscustomobject]@{
                HardwareID = @('Xiaomi\VirtualDisplayDriver')
                Service = 'WUDFRd'
                InstanceId = 'DISPLAY-OTHER-PARENT'
                Present = $false
            }) `
            -Properties @{
                'DISPLAY-OTHER-PARENT|DEVPKEY_Device_Parent' = 'OTHER-BUS'
            } `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        $result = & $script:removeBlock
        Assert-Equal $result 'missing' 'result'
        Assert-Equal @(Get-Calls '/remove-device').Count 0 'remove count'
    }
}

Invoke-Test 'device driver identity mismatch aborts removal' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -AllDevices @([pscustomobject]@{
                HardwareID = @('Xiaomi\VirtualDisplayDriver')
                Service = 'WUDFRd'
                InstanceId = 'DISPLAY-STALE'
                Present = $false
            }) `
            -Properties @{
                'DISPLAY-STALE|DEVPKEY_Device_Parent' = 'ROOT-BUS'
                'DISPLAY-STALE|DEVPKEY_Device_DriverInfPath' = 'oem99.inf'
            } `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        Assert-Throws { & $script:removeBlock } 'Virtual device driver identity changed.'
        Assert-Equal @(Get-Calls '/remove-device').Count 0 'remove count'
        Assert-Equal @(Get-Calls '/delete-driver').Count 0 'delete count'
    }
}

Invoke-Test 'present virtual display aborts removal' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -AllDevices @([pscustomobject]@{
                HardwareID = @('Xiaomi\VirtualDisplayDriver')
                Service = 'WUDFRd'
                InstanceId = 'DISPLAY-PRESENT'
                Present = $true
            }) `
            -Properties @{
                'DISPLAY-PRESENT|DEVPKEY_Device_Parent' = 'ROOT-BUS'
            } `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        Assert-Throws { & $script:removeBlock } 'A matching virtual device is present.'
        Assert-Equal @(Get-Calls '/remove-device').Count 0 'remove count'
    }
}

Invoke-Test 'changed owner blocks removal' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = @{ Managed = '1'; VendorOwner = 'user' }
        $script:ownerRecord = New-OwnerRecord $ownerValues
        $script:ownerExists = $true
        function Test-Path {
            param([string]$LiteralPath)
            $LiteralPath -eq $owner
        }
        function Get-Item {
            param([string]$LiteralPath)
            $script:ownerRecord
        }
        $state = Get-PadState
        Assert-Equal $state 'changed' 'state'
        Assert-Throws { & $script:removeBlock } 'Cannot remove driver state: changed'
        Assert-Equal @(Get-Calls '/delete-driver').Count 0 'delete count'
    }
}

Invoke-Test 'pad bus with another child aborts removal' {
    Invoke-Isolated 'pad-drivers' 'remove' {
        $busPackage = New-Package 'XiaomiBusEnumerator' 'oem20.inf' 'xiaomibusenumerator.inf_amd64_offline'
        $hidPackage = New-Package 'VirtualHID' 'oem21.inf' 'virtualhid.inf_amd64_offline'
        $ownerValues = @{
            Managed = '1'
            XiaomiBusEnumerator = "$($busPackage.Name)|$($busPackage.Package)"
            VirtualHID = "$($hidPackage.Name)|$($hidPackage.Package)"
            Instance = 'ROOT-BUS'
        }
        $busDevice = [pscustomobject]@{
            DeviceID = 'ROOT-BUS'
            HardwareID = @('Root\XiaomiBusEnumerator')
            Service = 'XiaomiBusEnumerator'
        }
        . Set-RemovalMocks -Packages @($busPackage, $hidPackage) -OwnerValues $ownerValues `
            -PadDevices @($busDevice) -AllDevices @($busDevice) `
            -Properties @{
                'ROOT-BUS|DEVPKEY_Device_Children' = @('CHILD-HID', 'CHILD-OTHER')
                'CHILD-HID|DEVPKEY_Device_HardwareIds' = @('Xiaomi\VirtualHID')
                'CHILD-OTHER|DEVPKEY_Device_HardwareIds' = @('USB\VID_FFFF')
            }
        Assert-Isolated
        Assert-Throws { & $script:removeBlock } 'The virtual bus has other devices.'
        Assert-Equal @(Get-Calls '/remove-device').Count 0 'remove count'
    }
}

Invoke-Test 'pad removal removes managed HID child and bus' {
    Invoke-Isolated 'pad-drivers' 'remove' {
        $busPackage = New-Package 'XiaomiBusEnumerator' 'oem20.inf' 'xiaomibusenumerator.inf_amd64_offline'
        $hidPackage = New-Package 'VirtualHID' 'oem21.inf' 'virtualhid.inf_amd64_offline'
        $ownerValues = @{
            Managed = '1'
            XiaomiBusEnumerator = "$($busPackage.Name)|$($busPackage.Package)"
            VirtualHID = "$($hidPackage.Name)|$($hidPackage.Package)"
            Instance = 'ROOT-BUS'
        }
        $busDevice = [pscustomobject]@{
            DeviceID = 'ROOT-BUS'
            HardwareID = @('Root\XiaomiBusEnumerator')
            Service = 'XiaomiBusEnumerator'
        }
        $childDevice = [pscustomobject]@{
            HardwareID = @('Xiaomi\VirtualHID')
            Service = 'VirtualHID'
            InstanceId = 'CHILD-HID'
            Present = $true
        }
        . Set-RemovalMocks -Packages @($busPackage, $hidPackage) -OwnerValues $ownerValues `
            -PadDevices @($busDevice) -AllDevices @($busDevice, $childDevice) `
            -Properties @{
                'ROOT-BUS|DEVPKEY_Device_Children' = @('CHILD-HID')
                'CHILD-HID|DEVPKEY_Device_HardwareIds' = @('Xiaomi\VirtualHID')
                'CHILD-HID|DEVPKEY_Device_Parent' = 'ROOT-BUS'
                'CHILD-HID|DEVPKEY_Device_DriverInfPath' = $hidPackage.Name
            }
        Assert-Isolated
        $result = & $script:removeBlock
        Assert-Equal $result 'missing' 'result'
        $removeCalls = @(Get-Calls '/remove-device')
        Assert-Equal $removeCalls.Count 2 'remove count'
        Assert-Equal $removeCalls[0].Arguments[1] 'CHILD-HID' 'child removal'
        Assert-Equal $removeCalls[1].Arguments[1] 'ROOT-BUS' 'bus removal'
    }
}

Invoke-Test 'package identity mismatch aborts removal' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        $ownerValues['VirtualDisplayDriver'] = 'oem99.inf|virtualdisplaydriver.inf_amd64_stale'
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        Assert-Throws { & $script:removeBlock } 'Driver package identity changed.'
        Assert-Equal @(Get-Calls '/delete-driver').Count 0 'delete count'
        Assert-Equal $script:ownerExists $true 'owner'
    }
}

Invoke-Test 'restart required after removal reports pending' {
    Invoke-Isolated 'cast-drivers' 'remove' {
        $ownerValues = New-CastOwnerValues @($displayPackage, $audioPackage)
        . Set-RemovalMocks -Packages @($displayPackage, $audioPackage) -OwnerValues $ownerValues `
            -ExitCodes @(0, 3010) `
            -BusValues @{ Managed = '1'; Instance = 'ROOT-BUS' }
        Assert-Isolated
        $result = & $script:removeBlock
        Assert-Equal $result 'pending' 'result'
        Assert-Equal $script:restartRequired $true 'restart flag'
        Assert-Equal $script:ownerExists $false 'owner'
    }
}

try {
    $exitCode = if ($script:failures.Count) { 1 } else { 0 }
} finally {
    foreach ($environmentName in $originalEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($environmentName, $originalEnvironment[$environmentName], 'Process')
    }
}

if ($script:failures.Count) {
    foreach ($failure in $script:failures) {
        Write-Host "FAIL $failure" -ForegroundColor Red
    }
    Write-Host "$($script:failures.Count) driver test(s) failed; $($script:passed) passed."
    exit $exitCode
}

Write-Host "$($script:passed) driver tests passed."
