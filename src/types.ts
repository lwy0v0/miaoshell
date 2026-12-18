export interface Entry {
  id: string;
  name: string;
  dir: string;
  command: string;
  description: string;
  tags: string[];
  shell: string;
  category: string;
  pin: boolean;
  use_count: number;
  last_used_at: number;
  created_at: number;
  updated_at: number;
}

export interface Settings {
  launch_mode: string;
  shell: string;
  theme: string;
  use_windows_terminal: boolean;
}

export interface AppInfo {
  version: string;
  exe: string;
  data_file: string;
  data_dir: string;
  shell_script: string;
  profile: string;
  shell_installed: boolean;
  wt_available: boolean;
}

export function emptyEntry(): Entry {
  return {
    id: "",
    name: "",
    dir: "",
    command: "",
    description: "",
    tags: [],
    shell: "",
    category: "",
    pin: false,
    use_count: 0,
    last_used_at: 0,
    created_at: 0,
    updated_at: 0,
  };
}

export const defaultSettings: Settings = {
  launch_mode: "tab",
  shell: "powershell",
  theme: "dark",
  use_windows_terminal: true,
};
