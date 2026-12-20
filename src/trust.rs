use anyhow::{Context, Result, ensure};
use std::fs::File;
use std::os::windows::fs::OpenOptionsExt;
use std::os::windows::{ffi::OsStrExt, io::AsRawHandle};
use std::path::Path;
use std::ptr::null_mut;
use windows_sys::Win32::Security::{Cryptography::*, WinTrust::*};

pub fn open_verified(path: &Path) -> Result<(File, String)> {
    let path = std::path::absolute(path)?;
    let file = File::options()
        .read(true)
        .share_mode(1)
        .open(&path)
        .with_context(|| format!("无法打开 {}", path.display()))?;
    let wide: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
    let mut info = WINTRUST_FILE_INFO {
        cbStruct: size_of::<WINTRUST_FILE_INFO>() as u32,
        pcwszFilePath: wide.as_ptr(),
        hFile: file.as_raw_handle(),
        ..Default::default()
    };
    let mut data = WINTRUST_DATA {
        cbStruct: size_of::<WINTRUST_DATA>() as u32,
        dwUIChoice: WTD_UI_NONE,
        dwUnionChoice: WTD_CHOICE_FILE,
        Anonymous: WINTRUST_DATA_0 { pFile: &mut info },
        dwStateAction: WTD_STATEACTION_VERIFY,
        dwProvFlags: WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT,
        ..Default::default()
    };
    let mut action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    let status = unsafe { WinVerifyTrustEx(null_mut(), &mut action, &mut data) };
    let result = if status == 0 {
        organization(&data)
    } else {
        Err(anyhow::anyhow!("Authenticode 验证失败 0x{status:08X}"))
    };
    data.dwStateAction = WTD_STATEACTION_CLOSE;
    unsafe { WinVerifyTrustEx(null_mut(), &mut action, &mut data) };
    let publisher = result?;
    ensure!(
        matches!(
            publisher.as_str(),
            "北京小米智能科技有限公司" | "Xiaomi Communications Co., Ltd."
        ),
        "签名组织不匹配，实际为 {publisher}"
    );
    Ok((file, publisher))
}

fn organization(data: &WINTRUST_DATA) -> Result<String> {
    let mut name = [0u16; 256];
    let length = unsafe {
        let provider = WTHelperProvDataFromStateData(data.hWVTStateData);
        ensure!(!provider.is_null(), "无法读取签名验证状态");
        let signer = WTHelperGetProvSignerFromChain(provider, 0, 0, 0);
        ensure!(!signer.is_null(), "缺少签名者");
        let leaf = WTHelperGetProvCertFromChain(signer, 0);
        ensure!(!leaf.is_null(), "缺少签名证书");
        CertGetNameStringW(
            (*leaf).pCert,
            CERT_NAME_ATTR_TYPE,
            0,
            szOID_ORGANIZATION_NAME.cast(),
            name.as_mut_ptr(),
            name.len() as u32,
        )
    };
    ensure!(length > 1, "证书没有组织名");
    Ok(String::from_utf16(&name[..length as usize - 1])?)
}
