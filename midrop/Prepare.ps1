param([string]$Upstream = "$PSScriptRoot\..\.local\upstream-MIPCPlus")
$ErrorActionPreference = 'Stop'
$revision = '69e6d5e759d8c3c2182abb4a4715da7d4c290aae'
if (!(Test-Path -LiteralPath $Upstream)) {
    git clone --depth 1 --branch v3.0.5 https://github.com/Higanoneko/MIPCPlus.git $Upstream
    if ($LASTEXITCODE) { throw '无法取得 MIPCPlus v3.0.5' }
}
$source = [IO.Directory]::CreateDirectory("$PSScriptRoot\target\source").FullName
git -C $Upstream archive --format=zip -o "$source\original.zip" $revision LICENSE midrop/NOTICE.txt midrop/AppxManifest.xml midrop/exports.def midrop/src/lib.rs midrop/src/main.rs midrop/src/selection.rs midrop/src/share.rs midrop/src/shell.rs
if ($LASTEXITCODE) { throw '无法读取指定版本的 MiDropExt 源码' }
[IO.Compression.ZipFile]::ExtractToDirectory("$source\original.zip", $source, $true)
$src = [IO.Directory]::CreateDirectory("$source\src").FullName
Copy-Item -Path "$source\midrop\src\*.rs" -Destination $src
Copy-Item -LiteralPath "$source\midrop\exports.def" -Destination $source
Copy-Item -LiteralPath "$PSScriptRoot\dispatch.rs" -Destination "$source\src"
$class = '0f974404-e812-48aa-9f64-d3720c93587e'
$shell = Get-Content -LiteralPath "$source\src\shell.rs" -Raw
$shell = $shell.Replace('0x0a4d891b_df01_4a96_9a3c_652afbb97a54', '0x' + $class.Replace('-', '_')).Replace('.try_update(', '.fetch_update(')
[IO.File]::WriteAllText("$source\src\shell.rs", $shell)
$manifest = Get-Content -LiteralPath "$source\midrop\AppxManifest.xml" -Raw
$version = (cargo metadata --manifest-path "$PSScriptRoot\Cargo.toml" --locked --no-deps --format-version 1 | ConvertFrom-Json).packages[0].version
$manifest = $manifest.Replace('0A4D891B-DF01-4A96-9A3C-652AFBB97A54', $class).Replace('Higanoneko.MIPCPlus.MiDropExt','HyperFluent.MiDropExt').Replace('Higanoneko','HyperFluent').Replace('MIPCPlus','HyperFluent').Replace('3.0.5.0',"$version.0").Replace('DisplayName="小米互传"', 'DisplayName="小米互传 · HyperFluent"')
[IO.File]::WriteAllText("$source\AppxManifest.xml", $manifest)
