use crate::installer::Installer;
use anyhow::{Context, Result, ensure};
use serde::{Deserialize, Serialize};
use std::path::PathBuf;
use std::sync::LazyLock;

#[derive(Serialize)]
pub struct Component {
    pub id: &'static str,
    pub archive: &'static str,
    pub member: &'static str,
    pub directory: &'static str,
    pub path: PathBuf,
}

const VERSION_DIR: &str = r"${defaultInstallDir}\${productVersion}";
#[derive(Clone, Copy, Deserialize)]
pub struct Profile {
    pub version: &'static str,
    pub service: &'static str,
    pub id: &'static str,
    pub tier: &'static str,
}

pub static PROFILES: LazyLock<Vec<Profile>> = LazyLock::new(|| {
    serde_json::from_str(include_str!("../compatibility/runtimes.json"))
        .expect("invalid embedded runtime catalog")
});

pub fn primary() -> Profile {
    *PROFILES
        .iter()
        .find(|item| item.tier == "primary")
        .expect("missing primary runtime")
}

pub fn profile(version: &str) -> Option<Profile> {
    PROFILES
        .iter()
        .copied()
        .find(|item| item.version == version)
}

pub fn components(installer: &Installer) -> Result<Vec<Component>> {
    if profile(&installer.manifest.product_version).is_none() {
        return Ok(Vec::new());
    }
    let mut result = Vec::new();
    for (id, archive, member) in [
        ("host", "main", "XiaomiPCManager.exe"),
        ("command", "main", "xpmcli.exe"),
        ("mi-service", "dependences", "MiService2_Setup.exe"),
        ("business", "main", "XiaomiHost.exe"),
        ("share-host", "main", r"MiSmartShare\MiSmartShareHost.exe"),
        ("control-center", "main", "XiaomiPCManager.dll"),
        ("transfer", "main", r"MiSmartShare\MiDropTransfer.dll"),
        ("libeay", "main", r"MiSmartShare\libeay32.dll"),
        ("ssleay", "main", r"MiSmartShare\ssleay32.dll"),
        ("shell", "shellExt", "MiDropShellExt.dll"),
        ("continuity", "main", r"MiSmartShare\micont_service.exe"),
        ("rtm", "main", r"MiSmartShare\micont_rtm.dll"),
        ("clipboard", "main", "XiaomiClipboard.exe"),
        ("screen", "main", r"MiSmartShare\MiScreenShare.exe"),
        (
            "subtitle",
            "main",
            r"modules\svrc\subtitle\SubtitleTranscription.exe",
        ),
    ] {
        let package = installer
            .manifest
            .packages
            .iter()
            .find(|package| package.name == archive)
            .with_context(|| format!("清单缺少 {archive}"))?;
        ensure!(
            package.files.iter().any(|file| file == member),
            "清单缺少 {member}"
        );
        let directory = match archive {
            "shellExt" => "MiSmartShare",
            "main" | "dependences" => "",
            _ => anyhow::bail!("未适配的归档 {archive}"),
        };
        let mut destination = PathBuf::from(VERSION_DIR);
        if !directory.is_empty() {
            destination.push(directory);
        }
        ensure!(
            package.destination.as_deref() == destination.to_str(),
            "{archive} 安装路径变化"
        );
        result.push(Component {
            id,
            archive,
            member,
            directory,
            path: PathBuf::from(directory).join(member),
        });
    }
    Ok(result)
}
