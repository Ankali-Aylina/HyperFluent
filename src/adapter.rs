use crate::installer::Installer;
use anyhow::{Context, Result, ensure};
use serde::Serialize;
use std::path::PathBuf;

#[derive(Serialize)]
pub struct Component {
    pub id: &'static str,
    pub archive: &'static str,
    pub member: &'static str,
    pub directory: &'static str,
    pub path: PathBuf,
}

const VERSION_DIR: &str = r"${defaultInstallDir}\${productVersion}";
#[derive(Clone, Copy)]
pub struct Profile {
    pub version: &'static str,
    pub service: &'static str,
    pub id: &'static str,
}

pub const PROFILES: [Profile; 2] = [
    Profile {
        version: "6.0.0.39",
        service: "4.1.1.726",
        id: "pcmanager-6.0.0.39/v2",
    },
    Profile {
        version: "6.0.2.47",
        service: "4.1.1.870",
        id: "pcmanager-6.0.2.47/v2",
    },
];

pub fn profile(version: &str) -> Option<Profile> {
    PROFILES.into_iter().find(|item| item.version == version)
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
