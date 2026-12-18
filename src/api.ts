import { invoke } from "@tauri-apps/api/core";
import type { AppInfo, Entry, Settings } from "./types";

export async function listEntries(): Promise<Entry[]> {
  return invoke<Entry[]>("list_entries");
}

export async function saveEntry(entry: Entry): Promise<Entry> {
  return invoke<Entry>("save_entry", { entry });
}

export async function deleteEntry(id: string): Promise<void> {
  return invoke("delete_entry", { id });
}

export async function runEntry(id: string, mode: "tab" | "window"): Promise<string> {
  return invoke<string>("run_entry", { id, mode });
}

export async function openDir(id: string): Promise<void> {
  return invoke("open_dir", { id });
}

export async function getSettings(): Promise<Settings> {
  return invoke<Settings>("get_settings");
}

export async function saveSettings(settings: Settings): Promise<Settings> {
  return invoke<Settings>("save_settings", { settings });
}

export async function installShell(): Promise<string> {
  return invoke<string>("install_shell");
}

export async function appInfo(): Promise<AppInfo> {
  return invoke<AppInfo>("app_info");
}

export async function revealData(): Promise<void> {
  return invoke("reveal_data");
}

export async function pickFolder(): Promise<string | null> {
  const result = await invoke<string | null>("pick_folder");
  return result ?? null;
}

export interface SpawnOptions {
  shell?: string;
  dir?: string;
  command?: string;
  cols?: number;
  rows?: number;
}

export async function ptySpawn(opts: SpawnOptions): Promise<string> {
  return invoke<string>("pty_spawn", opts as Record<string, unknown>);
}

export async function ptyClose(id: string): Promise<void> {
  return invoke("pty_close", { id });
}
