use std::{env, ffi::OsStr, fs, os::windows::ffi::OsStrExt};
use windows_sys::Win32::System::LibraryLoader::{BeginUpdateResourceW, EndUpdateResourceW, UpdateResourceW};

fn wide(s: &str) -> Vec<u16> {
    OsStr::new(s).encode_wide().chain(Some(0)).collect()
}

fn main() {
    let args: Vec<String> = env::args().collect();
    if args.len() < 3 {
        eprintln!("usage: seticon <exe> <ico>");
        std::process::exit(1);
    }
    let ico = fs::read(&args[2]).expect("ico");
    let count = u16::from_le_bytes([ico[4], ico[5]]) as usize;
    let mut group = Vec::new();
    group.extend_from_slice(&0u16.to_le_bytes());
    group.extend_from_slice(&1u16.to_le_bytes());
    group.extend_from_slice(&(count as u16).to_le_bytes());
    let exe = wide(&args[1]);
    unsafe {
        let handle = BeginUpdateResourceW(exe.as_ptr(), 0);
        if handle.is_null() {
            panic!("BeginUpdateResourceW failed");
        }
        for i in 0..count {
            let entry = &ico[6 + i * 16..6 + (i + 1) * 16];
            let size = u32::from_le_bytes([entry[8], entry[9], entry[10], entry[11]]) as usize;
            let offset = u32::from_le_bytes([entry[12], entry[13], entry[14], entry[15]]) as usize;
            let data = &ico[offset..offset + size];
            let id = (i + 1) as u16;
            let ok = UpdateResourceW(handle, 3 as *const u16, id as *const u16, 1033, data.as_ptr() as *const _, size as u32);
            if ok == 0 {
                panic!("icon resource failed");
            }
            group.extend_from_slice(&entry[0..8]);
            group.extend_from_slice(&(size as u32).to_le_bytes());
            group.extend_from_slice(&id.to_le_bytes());
        }
        let ok = UpdateResourceW(handle, 14 as *const u16, 1 as *const u16, 1033, group.as_ptr() as *const _, group.len() as u32);
        if ok == 0 {
            panic!("icon group failed");
        }
        if EndUpdateResourceW(handle, 0) == 0 {
            panic!("EndUpdateResourceW failed");
        }
    }
    println!("icon embedded: {count} images");
}
