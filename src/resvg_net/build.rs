//! Embeds a Windows version resource into resvg_net.dll, so tools that inspect file versions
//! (installers, signing and validation scripts) see the Cimbalino.Resvg version.
//!
//! The version comes from CIMBALINO_RESVG_VERSION (set by CI and Native.targets to the package
//! version, e.g. 1.2.3 or 1.2.3-beta.1), falling back to the crate version.

fn main() {
    println!("cargo:rerun-if-env-changed=CIMBALINO_RESVG_VERSION");

    #[cfg(windows)]
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("windows") {
        windows::embed_version_resource();
    }
}

#[cfg(windows)]
mod windows {
    use std::env;
    use winresource::{VersionInfo, WindowsResource};

    pub fn embed_version_resource() {
        let version = env::var("CIMBALINO_RESVG_VERSION")
            .ok()
            .filter(|v| !v.is_empty())
            .unwrap_or_else(|| env::var("CARGO_PKG_VERSION").unwrap());

        // The numeric version has four 16-bit parts; pre-release and build suffixes only go
        // into the ProductVersion text.
        let mut parts = [0u16; 4];
        let numeric = version.split(['-', '+']).next().unwrap_or_default();
        for (part, text) in parts.iter_mut().zip(numeric.split('.')) {
            *part = text
                .parse()
                .unwrap_or_else(|_| panic!("invalid version '{version}'"));
        }
        let packed = parts.iter().fold(0u64, |acc, &p| acc << 16 | u64::from(p));
        let file_version = parts.map(|p| p.to_string()).join(".");

        WindowsResource::new()
            .set("ProductName", "Cimbalino.Resvg")
            .set("FileDescription", "Cimbalino.Resvg native library (resvg)")
            .set("CompanyName", "Pedro Lamas")
            .set("LegalCopyright", "Copyright (c) Pedro Lamas")
            .set("OriginalFilename", "resvg_net.dll")
            .set("InternalName", "resvg_net")
            .set("FileVersion", &file_version)
            .set("ProductVersion", &version)
            .set_version_info(VersionInfo::FILEVERSION, packed)
            .set_version_info(VersionInfo::PRODUCTVERSION, packed)
            // VFT_DLL
            .set_version_info(VersionInfo::FILETYPE, 2)
            .compile()
            .expect("failed to compile the Windows version resource");
    }
}
