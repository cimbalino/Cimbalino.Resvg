use std::cell::RefCell;
use std::ffi::{CString, c_char};
use std::fmt;

/// Status returned by every fallible export. Mirrors `ResvgStatus` on the managed side.
#[repr(u32)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum RvnStatus {
    Ok = 0,
    InvalidArgument = 1,
    ParseError = 2,
    BufferTooSmall = 3,
    IoError = 4,
    InvalidState = 5,
    Panic = 6,
}

#[derive(Debug)]
pub enum Error {
    InvalidArgument(String),
    Parse(String),
    BufferTooSmall { required: usize, actual: usize },
    Io(String),
    InvalidState(String),
}

impl Error {
    pub fn status(&self) -> RvnStatus {
        match self {
            Error::InvalidArgument(_) => RvnStatus::InvalidArgument,
            Error::Parse(_) => RvnStatus::ParseError,
            Error::BufferTooSmall { .. } => RvnStatus::BufferTooSmall,
            Error::Io(_) => RvnStatus::IoError,
            Error::InvalidState(_) => RvnStatus::InvalidState,
        }
    }
}

impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Error::InvalidArgument(m) | Error::Parse(m) | Error::Io(m) | Error::InvalidState(m) => {
                f.write_str(m)
            }
            Error::BufferTooSmall { required, actual } => {
                write!(
                    f,
                    "buffer is too small: {required} bytes required, {actual} provided"
                )
            }
        }
    }
}

thread_local! {
    static LAST_ERROR: RefCell<Option<CString>> = const { RefCell::new(None) };
}

pub fn set_last_error(message: &str) {
    // Interior NULs cannot appear in a C string; replace them rather than lose the message.
    let message = CString::new(message.replace('\0', " ")).unwrap_or_default();
    LAST_ERROR.with(|e| *e.borrow_mut() = Some(message));
}

pub fn last_error_ptr() -> *const c_char {
    LAST_ERROR.with(|e| e.borrow().as_ref().map_or(std::ptr::null(), |m| m.as_ptr()))
}
