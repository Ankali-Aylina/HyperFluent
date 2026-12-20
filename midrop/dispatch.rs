use anyhow::{Context, Result, ensure};
use mipcplus_midrop::selection::Selection;
use std::process::Command;

pub fn send(files: Selection) -> Result<()> {
    let helper = std::env::current_exe()?;
    let root = helper
        .parent()
        .and_then(|dir| dir.parent())
        .context("无法定位 HyperFluent")?;
    ensure!(
        files.paths().all(|path| path.is_file() || path.is_dir()),
        "有文件或文件夹已不可用，请重新选择"
    );
    Command::new(root.join("HyperFluent.Desktop.exe"))
        .current_dir(root)
        .arg("--send")
        .args(files.paths())
        .spawn()
        .context("无法打开 HyperFluent 设备选择窗口")?;
    Ok(())
}
