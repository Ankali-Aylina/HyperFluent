use crate::{adapter, drivers, installer, stage, trust};
use anyhow::{Context, Result, ensure};
use serde_json::json;
use std::io::Cursor;
use std::path::Path;

fn sample(product: &str, version: &str) -> Vec<u8> {
    let manifest = serde_json::to_vec(&json!({
        "productName": product, "productVersion": version,
        "mainAppName": format!("{product}.exe"), "support_tm_list": ["TM2420"],
        "packages": [{"name":"main", "files":["example"]}]
    }))
    .unwrap();
    let mut bytes = vec![0; 512];
    bytes[..2].copy_from_slice(b"MZ");
    bytes[60] = 64;
    bytes[64..68].copy_from_slice(b"PE\0\0");
    bytes[70] = 1;
    bytes[84] = 160;
    bytes[88..90].copy_from_slice(&0x20bu16.to_le_bytes());
    bytes[264..268].copy_from_slice(&512u32.to_le_bytes());
    bytes.extend_from_slice(b"TS\0\0\x02\0\0\0");
    bytes.extend_from_slice(&1u32.to_le_bytes());
    bytes.extend_from_slice(&[0; 16]);
    bytes.extend_from_slice(&(manifest.len() as u32).to_le_bytes());
    bytes.extend(manifest);
    bytes.extend_from_slice(&2u32.to_le_bytes());
    bytes.extend_from_slice(b"main");
    bytes.extend_from_slice(&[0; 12]);
    bytes.extend_from_slice(&32u32.to_le_bytes());
    bytes.extend_from_slice(b"7z\xbc\xaf\x27\x1c");
    bytes.extend_from_slice(&[0; 26]);
    let certificate = (bytes.len() as u32).next_multiple_of(8);
    bytes[232..236].copy_from_slice(&certificate.to_le_bytes());
    bytes
}

#[test]
fn installer_requires_expected_product_records_and_components() {
    let primary = adapter::primary();
    let bytes = sample("XiaomiPCManager", primary.version);
    let package = installer::parse(&mut Cursor::new(&bytes)).unwrap();
    assert!(adapter::components(&package).is_err());
    let unknown = sample("XiaomiPCManager", "99.0.0.1");
    let foreign = installer::parse(&mut Cursor::new(unknown)).unwrap();
    assert!(adapter::components(&foreign).unwrap().is_empty());
    assert!(adapter::profile("99.0.0.1").is_none());
    let service = sample("MiService", primary.service);
    assert!(installer::parse(&mut Cursor::new(&service)).is_err());
    assert!(installer::parse_service(primary.service, &mut Cursor::new(&service)).is_ok());
    assert!(installer::parse_service("0.0.0.1", &mut Cursor::new(service)).is_err());
    for offset in [0, 64, 232, 512, 520, bytes.len() - 32] {
        let mut damaged = bytes.clone();
        damaged[offset] = 0;
        assert!(
            installer::parse(&mut Cursor::new(damaged)).is_err(),
            "offset {offset}"
        );
    }
}

#[test]
fn service_runtime_is_needed_in_both_executable_directories() {
    let mut files = Vec::new();
    let absent = std::env::temp_dir().join(format!("hf-no-crt-{}", std::process::id()));
    for name in ["msvcp140.dll", "VCRUNTIME140.dll", "vcruntime140_1.dll"] {
        files.push(name.to_owned());
        let error = stage::check_service_runtime(&files, &absent).unwrap_err();
        assert!(error.to_string().contains(&name.to_ascii_lowercase()));
        files.push(format!(r"MiSmartShare\{name}"));
    }
    stage::check_service_runtime(&files, &absent).unwrap();
}

#[test]
fn reject_invalid_driver_plan_before_touching_windows() {
    for groups in [
        vec!["unknown"],
        vec!["cast-drivers", "pad-drivers"],
        vec!["pad-drivers", "pad-drivers"],
    ] {
        let options = groups.into_iter().map(str::to_owned).collect::<Vec<_>>();
        assert!(drivers::check_plan(adapter::primary(), &options).is_err());
    }
}

#[test]
#[ignore = "requires signed Xiaomi installer; run eng/Check-Upstream.ps1"]
fn upstream() -> Result<()> {
    let path = std::env::var("HF_INSPECT_INSTALLER")?;
    let (mut input, _) = trust::open_verified(Path::new(&path))?;
    let package = installer::parse(&mut input)?;
    let version = &package.manifest.product_version;
    let root = std::env::temp_dir().join(format!("hf-audit-{}", std::process::id()));
    std::fs::create_dir(&root)?;
    let result = (|| -> Result<()> {
        let script = "dist/static/js/main.js";
        stage::unpack(&mut input, &package, "main", &root, &[script.to_owned()])?;
        let code = std::fs::read_to_string(root.join(script))?;
        let required = [
            "padshare.coop.dropToPad",
            "padshare.share.start",
            "desktop.open",
            "netcollab.connect",
            "relayBox.clipboardSync.getSwitch",
            "handoff.getSwitch",
            "featureSettings.getFeature",
            "get_workLoad_mode",
            "get_ac_power_status",
            "set_workLoad_mode",
            "get_first_set_powersave",
        ];
        let missing = required
            .iter()
            .filter(|method| !code.contains(**method))
            .collect::<Vec<_>>();
        println!(
            "runtime={version} interface markers={} missing={missing:?}",
            required.len()
        );
        let profile = adapter::profile(version).context("unadapted version; no deployment")?;
        ensure!(
            std::env::var("HF_EXPECT_RUNTIME")? == profile.version,
            "runtime changed"
        );
        let components = adapter::components(&package)?;
        let main = package
            .manifest
            .packages
            .iter()
            .find(|item| item.name == "main")
            .unwrap();
        let models = package.manifest.models.as_ref().unwrap();
        let catalog: Vec<serde_json::Value> =
            serde_json::from_str(include_str!("../compatibility/runtimes.json"))?;
        let baseline = catalog
            .iter()
            .find(|entry| entry["version"] == profile.version)
            .unwrap();
        println!(
            "adapter={} main={} models={} components={}",
            profile.id,
            main.files.len(),
            models.len(),
            components.len()
        );
        ensure!(
            baseline["mainFiles"] == main.files.len() && baseline["models"] == models.len(),
            "package inventory changed"
        );
        ensure!(missing.is_empty(), "review upstream interface changes");
        let runtime = root.join("runtime");
        let ids = [
            "host",
            "control-center",
            "business",
            "command",
            "share-host",
            "transfer",
            "shell",
        ]
        .map(str::to_owned);
        stage::extract(&mut input, &package, &components, &ids, &runtime)?;
        stage::deploy_services(profile, &mut input, &package, &runtime, true, true)?;
        ensure!(
            stage::deploy_services(profile, &mut input, &package, &runtime, false, true).is_err(),
            "duplicate device service accepted"
        );
        Ok(())
    })();
    stage::finish_staging(&root, result)
}
