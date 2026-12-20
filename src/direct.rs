use crate::{adapter::Profile, runtime, trust};
use anyhow::{Context, Result, ensure};
use std::process::Command;

pub fn run(profile: Profile, action: &str) -> Result<String> {
    ensure!(
        matches!(action, "status" | "enable" | "remove"),
        "未知直连操作"
    );
    let root = runtime::managed(profile)?;
    let program = root.join(r"MiSmartShare\micont_service.exe");
    let _verified = if action == "enable" {
        runtime::verify(profile, &root)?;
        Some(trust::open_verified(&program)?)
    } else {
        None
    };
    let system = crate::stage::system_directory()?;
    let output = Command::new(system.join(r"WindowsPowerShell\v1.0\powershell.exe"))
        .current_dir(&system)
        .env(
            "PSModulePath",
            system.join(r"WindowsPowerShell\v1.0\Modules"),
        )
        .env("HF_RUNTIME_VERSION", profile.version)
        .env("HF_DIRECT_PROGRAM", program)
        .env("HF_DIRECT_ACTION", action)
        .args([
            "-NoProfile",
            "-NonInteractive",
            "-Command",
            include_str!("direct.ps1"),
        ])
        .output()
        .context("无法启动 Windows PowerShell")?;
    ensure!(
        output.status.success(),
        "{}",
        String::from_utf8_lossy(&output.stderr)
    );
    let result = String::from_utf8(output.stdout)?;
    Ok(result.trim().to_owned())
}
