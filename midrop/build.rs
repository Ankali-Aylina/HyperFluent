fn main() {
    println!("cargo:rerun-if-changed=target/source/exports.def");
    println!(
        "cargo:rustc-cdylib-link-arg=/DEF:{}/target/source/exports.def",
        env!("CARGO_MANIFEST_DIR")
    );
}
