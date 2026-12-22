use anyhow::{Result, ensure};
use std::cell::RefCell;
use std::fs::File;
use std::io::Write;
use std::os::windows::fs::OpenOptionsExt;

struct Reporter {
    pipe: File,
    current: usize,
    total: usize,
}

thread_local! {
    static REPORTER: RefCell<Option<Reporter>> = const { RefCell::new(None) };
}

pub fn connect(id: &str) -> Result<()> {
    ensure!(
        id.len() == 32 && id.bytes().all(|byte| byte.is_ascii_hexdigit()),
        "进度通道编号无效"
    );
    let pipe = File::options()
        .write(true)
        .security_qos_flags(0)
        .open(format!(r"\\.\pipe\HyperFluent.Progress.{id}"))?;
    REPORTER.set(Some(Reporter {
        pipe,
        current: 0,
        total: 0,
    }));
    Ok(())
}

pub fn begin(total: usize) {
    REPORTER.with_borrow_mut(|slot| {
        if let Some(report) = slot {
            report.total = total;
        }
    });
}

pub fn next(label: &str) {
    send(label, true);
}

pub fn detail(label: &str) {
    send(label, false);
}

pub fn failure(error: &anyhow::Error) {
    let label = format!("!ERROR {error:#}").replace(['\t', '\r', '\n'], " ");
    send(&label, false);
}

fn send(label: &str, advance: bool) {
    REPORTER.with_borrow_mut(|slot| {
        if let Some(report) = slot {
            report.current += usize::from(advance);
            if writeln!(report.pipe, "{}\t{}\t{label}", report.current, report.total).is_err() {
                *slot = None;
            }
        }
    });
}

pub fn driver(group: &str) -> &str {
    match group {
        "pad-drivers" => "虚拟总线和 HID",
        "cast-drivers" => "虚拟显示和音频",
        "camera-drivers" => "虚拟摄像头",
        _ => group,
    }
}
