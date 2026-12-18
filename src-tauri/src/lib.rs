pub mod cli;
pub mod commands;
pub mod init;
pub mod launcher;
pub mod log;
pub mod model;
pub mod pty;
pub mod store;

use std::sync::Mutex;

pub struct AppState(pub Mutex<store::Store>);
