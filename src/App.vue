<script setup lang="ts">
import { computed, nextTick, onMounted, ref } from "vue";
import * as api from "./api";
import { defaultSettings, emptyEntry } from "./types";
import type { AppInfo, Entry, Settings } from "./types";

const page = ref<"entries" | "settings">("entries");
const entries = ref<Entry[]>([]);
const settings = ref<Settings>({ ...defaultSettings });
const info = ref<AppInfo | null>(null);
const query = ref("");
const toast = ref<{ text: string; kind: "ok" | "err" } | null>(null);
let toastTimer: number | undefined;

const showForm = ref(false);
const editingId = ref("");
const form = ref<Entry>(emptyEntry());
const tagText = ref("");
const formError = ref("");
const nameEl = ref<HTMLInputElement | null>(null);

function notify(text: string, kind: "ok" | "err" = "ok") {
  toast.value = { text, kind };
  if (toastTimer) window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => (toast.value = null), 2600);
}

const grouped = computed(() => {
  const q = query.value.trim().toLowerCase();
  const list = entries.value
    .filter(
      (e) =>
        !q ||
        [e.name, e.dir, e.command, e.description, e.category, (e.tags || []).join(" ")]
          .join(" ")
          .toLowerCase()
          .includes(q),
    )
    .sort(
      (a, b) =>
        Number(b.pin) - Number(a.pin) ||
        (b.last_used_at || 0) - (a.last_used_at || 0) ||
        a.name.localeCompare(b.name, "zh"),
    );

  const map = new Map<string, Entry[]>();
  for (const e of list) {
    const cat = (e.category || "").trim() || "未分类";
    if (!map.has(cat)) map.set(cat, []);
    map.get(cat)!.push(e);
  }
  return [...map.entries()]
    .sort((a, b) => a[0].localeCompare(b[0], "zh"))
    .map(([name, items]) => ({ name, items }));
});

async function refresh() {
  entries.value = await api.listEntries();
}

function applyTheme(theme: string) {
  document.documentElement.dataset.theme = theme === "light" ? "light" : "dark";
}

async function boot() {
  try {
    settings.value = await api.getSettings();
    info.value = await api.appInfo();
    await refresh();
  } catch (err) {
    notify(String(err), "err");
  }
  applyTheme(settings.value.theme);
}

function openCreate() {
  editingId.value = "";
  form.value = emptyEntry();
  tagText.value = "";
  formError.value = "";
  showForm.value = true;
  nextTick(() => nameEl.value?.focus());
}

function openEdit(e: Entry) {
  editingId.value = e.id;
  form.value = { ...e, tags: [...(e.tags || [])] };
  tagText.value = (e.tags || []).join(", ");
  formError.value = "";
  showForm.value = true;
  nextTick(() => nameEl.value?.focus());
}

function closeForm() {
  showForm.value = false;
  editingId.value = "";
}

async function submitForm() {
  const f = form.value;
  const name = f.name.trim();
  if (!name) {
    formError.value = "请填写名称";
    return;
  }
  if (/\s/.test(name)) {
    formError.value = "名称不能包含空格";
    return;
  }
  if (!f.dir.trim()) {
    formError.value = "请填写目录";
    return;
  }

  const payload: Entry = {
    ...f,
    name,
    dir: f.dir.trim(),
    command: (f.command || "").trim(),
    description: (f.description || "").trim(),
    category: (f.category || "").trim(),
    tags: tagText.value
      .split(/[,，]/)
      .map((t) => t.trim())
      .filter(Boolean),
  };

  try {
    await api.saveEntry(payload);
    showForm.value = false;
    editingId.value = "";
    await refresh();
    notify(`已保存「${name}」`);
  } catch (err) {
    formError.value = String(err);
  }
}

async function browse() {
  try {
    const dir = await api.pickFolder();
    if (dir) form.value.dir = dir;
  } catch (err) {
    notify(String(err), "err");
  }
}

async function run(e: Entry, mode: "tab" | "window") {
  try {
    await api.runEntry(e.id, mode);
    await refresh();
    notify(`已启动「${e.name}」`);
  } catch (err) {
    notify(String(err), "err");
  }
}

async function openDir(e: Entry) {
  try {
    await api.openDir(e.id);
  } catch (err) {
    notify(String(err), "err");
  }
}

async function removeEntry(e: Entry) {
  if (!window.confirm(`删除「${e.name}」？`)) return;
  try {
    await api.deleteEntry(e.id);
    await refresh();
    notify(`已删除「${e.name}」`);
  } catch (err) {
    notify(String(err), "err");
  }
}

async function togglePin(e: Entry) {
  try {
    await api.saveEntry({ ...e, pin: !e.pin });
    await refresh();
  } catch (err) {
    notify(String(err), "err");
  }
}

async function updateSettings(patch: Partial<Settings>) {
  const next = { ...settings.value, ...patch };
  try {
    settings.value = await api.saveSettings(next);
    applyTheme(settings.value.theme);
    notify("设置已保存");
  } catch (err) {
    notify(String(err), "err");
  }
}

async function installShell() {
  try {
    await api.installShell();
    info.value = await api.appInfo();
    notify("Shell 集成已安装，重开 PowerShell 生效");
  } catch (err) {
    notify(String(err), "err");
  }
}

async function revealData() {
  try {
    await api.revealData();
  } catch (err) {
    notify(String(err), "err");
  }
}

function onKey(e: KeyboardEvent) {
  const ctrl = e.ctrlKey || e.metaKey;
  if (ctrl && e.key.toLowerCase() === "n") {
    e.preventDefault();
    openCreate();
  } else if (e.key === "Escape" && showForm.value) {
    closeForm();
  }
}

onMounted(() => {
  window.addEventListener("keydown", onKey);
  void boot();
});
</script>

<template>
  <div class="app">
    <aside class="sidebar">
      <div class="brand">
        <div class="logo">›_</div>
        <div>
          <div class="brand-name">miaoshell</div>
          <div class="brand-ver">v{{ info?.version ?? "0.1.0" }}</div>
        </div>
      </div>

      <nav class="nav">
        <button class="nav-item" :class="{ active: page === 'entries' }" @click="page = 'entries'">
          <span class="nav-ico">▸</span> 启动项
          <span class="nav-count">{{ entries.length }}</span>
        </button>
        <button class="nav-item" :class="{ active: page === 'settings' }" @click="page = 'settings'">
          <span class="nav-ico">⚙</span> 设置
        </button>
      </nav>

      <div class="side-tip">
        <div class="side-tip-title">终端里用</div>
        <code class="side-code">ms 名称</code>
        <code class="side-code">ms -List</code>
        <code class="side-code">ms -Add 名称 命令</code>
      </div>
    </aside>

    <main class="main">
      <template v-if="page === 'entries'">
        <header class="topbar">
          <input v-model="query" class="input search" placeholder="搜索名称、目录、命令…" />
          <button class="btn primary" @click="openCreate">＋ 新建</button>
        </header>

        <section class="content">
          <div v-if="grouped.length" class="groups">
            <div v-for="g in grouped" :key="g.name" class="group">
              <div class="group-title">{{ g.name }}</div>
              <div v-for="e in g.items" :key="e.id" class="row">
                <div class="row-main">
                  <div class="row-name">
                    <span v-if="e.pin" class="star">★</span>{{ e.name }}
                    <span v-if="e.description" class="row-desc">{{ e.description }}</span>
                  </div>
                  <div class="row-lines">
                    <span class="mono dim">{{ e.dir }}</span>
                    <span v-if="e.command" class="mono cmd">{{ e.command }}</span>
                  </div>
                </div>
                <div class="row-actions">
                  <button class="btn primary sm" @click="run(e, 'tab')">启动</button>
                  <button class="btn ghost sm" @click="run(e, 'window')">新窗</button>
                  <button class="btn ghost sm" @click="openDir(e)">目录</button>
                  <button class="btn ghost sm" @click="togglePin(e)">{{ e.pin ? "取消置顶" : "置顶" }}</button>
                  <button class="btn ghost sm" @click="openEdit(e)">编辑</button>
                  <button class="btn ghost danger sm" @click="removeEntry(e)">删除</button>
                </div>
              </div>
            </div>
          </div>

          <div v-else class="empty">
            <div class="empty-glyph">›_</div>
            <template v-if="entries.length === 0">
              <h2>还没有启动项</h2>
              <p>把常去的项目和要跑的命令存下来，以后在终端一条 ms 名称 就能直达。</p>
            </template>
            <template v-else>
              <h2>没有匹配「{{ query }}」</h2>
              <p>换个关键词，或者清空搜索。</p>
            </template>
            <button class="btn primary" @click="openCreate">＋ 新建第一个</button>
          </div>
        </section>
      </template>

      <section v-else class="settings">
        <h1>设置</h1>

        <div class="panel">
          <h2>打开方式</h2>
          <div class="choice-row">
            <button class="choice" :class="{ active: settings.launch_mode !== 'window' }"
                    @click="updateSettings({ launch_mode: 'tab' })">
              <b>新标签页</b><span>在 Windows Terminal 里开一个标签</span>
            </button>
            <button class="choice" :class="{ active: settings.launch_mode === 'window' }"
                    @click="updateSettings({ launch_mode: 'window' })">
              <b>新窗口</b><span>每次单独开一个终端窗口</span>
            </button>
          </div>
          <label class="check">
            <input type="checkbox" :checked="settings.use_windows_terminal"
                   @change="updateSettings({ use_windows_terminal: ($event.target as HTMLInputElement).checked })" />
            使用 Windows Terminal（{{ info?.wt_available ? "已检测到 wt.exe" : "未检测到，将退回 powershell.exe" }}）
          </label>
          <label class="row-inline">
            默认 Shell
            <select class="input small" :value="settings.shell"
                    @change="updateSettings({ shell: ($event.target as HTMLSelectElement).value })">
              <option value="powershell">powershell</option>
              <option value="pwsh">pwsh</option>
              <option value="cmd">cmd</option>
            </select>
          </label>
        </div>

        <div class="panel">
          <h2>外观</h2>
          <div class="choice-row">
            <button class="choice" :class="{ active: settings.theme !== 'light' }"
                    @click="updateSettings({ theme: 'dark' })"><b>深色</b><span>默认</span></button>
            <button class="choice" :class="{ active: settings.theme === 'light' }"
                    @click="updateSettings({ theme: 'light' })"><b>浅色</b><span>亮色界面</span></button>
          </div>
        </div>

        <div class="panel">
          <h2>PowerShell 集成</h2>
          <p class="muted">装好之后，在任意 PowerShell 窗口执行 ms 名称 就能在当前窗口 cd 到项目并跑命令。</p>
          <div class="kv"><span>状态</span><b :class="info?.shell_installed ? 'ok' : 'warn'">{{ info?.shell_installed ? "已安装" : "未安装" }}</b></div>
          <div class="kv"><span>shell 脚本</span><code>{{ info?.shell_script || "-" }}</code></div>
          <div class="kv"><span>PowerShell 配置</span><code>{{ info?.profile || "-" }}</code></div>
          <button class="btn primary" @click="installShell">
            {{ info?.shell_installed ? "重新安装集成" : "安装集成" }}
          </button>
        </div>

        <div class="panel">
          <h2>数据</h2>
          <div class="kv"><span>启动项文件</span><code>{{ info?.data_file || "-" }}</code></div>
          <div class="kv"><span>程序路径</span><code>{{ info?.exe || "-" }}</code></div>
          <button class="btn" @click="revealData">打开数据目录</button>
        </div>
      </section>
    </main>

    <div v-if="showForm" class="overlay" @mousedown.self="closeForm">
      <form class="dialog" @submit.prevent="submitForm">
        <h2>{{ editingId ? "编辑启动项" : "新建启动项" }}</h2>

        <label>名称 *<input ref="nameEl" v-model="form.name" class="input" placeholder="不含空格，例如 ms" /></label>
        <label>分类<input v-model="form.category" class="input" placeholder="右侧快捷运行按它分组，一般填项目名" /></label>
        <label>目录 *
          <div class="with-btn">
            <input v-model="form.dir" class="input mono" placeholder="D:\data\vue\miaoshell" />
            <button type="button" class="btn" @click="browse">选择…</button>
          </div>
        </label>
        <label>启动命令<input v-model="form.command" class="input mono" placeholder="pnpm dev（留空则只切换目录）" /></label>
        <label>Shell
          <select v-model="form.shell" class="input">
            <option value="">跟随全局设置</option>
            <option value="powershell">powershell</option>
            <option value="pwsh">pwsh</option>
            <option value="cmd">cmd</option>
          </select>
        </label>
        <label>标签<input v-model="tagText" class="input" placeholder="vue, 前端" /></label>
        <label>描述<input v-model="form.description" class="input" /></label>
        <label class="check"><input v-model="form.pin" type="checkbox" /> 置顶显示</label>

        <p v-if="formError" class="error">{{ formError }}</p>

        <div class="dialog-foot">
          <button type="button" class="btn ghost" @click="closeForm">取消</button>
          <button type="submit" class="btn primary">保存</button>
        </div>
      </form>
    </div>

    <div v-if="toast" class="toast" :class="toast.kind">{{ toast.text }}</div>
  </div>
</template>

<style scoped>
.app {
  display: grid;
  grid-template-columns: 200px 1fr;
  height: 100vh;
}

.sidebar {
  background: var(--bg2);
  border-right: 1px solid var(--border);
  padding: 16px 12px;
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.brand {
  display: flex;
  gap: 10px;
  align-items: center;
}

.logo {
  width: 34px;
  height: 34px;
  border-radius: 10px;
  display: grid;
  place-items: center;
  background: linear-gradient(135deg, var(--accent), var(--accent2));
  color: #fff;
  font-family: Consolas, monospace;
  font-weight: 700;
}

.brand-name {
  font-weight: 650;
}

.brand-ver {
  font-size: 11px;
  color: var(--faint);
  font-family: Consolas, monospace;
}

.nav {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.nav-item {
  display: flex;
  align-items: center;
  gap: 8px;
  border: 0;
  background: transparent;
  color: var(--muted);
  padding: 9px 10px;
  border-radius: 8px;
  cursor: pointer;
  text-align: left;
}

.nav-item:hover {
  background: var(--panel);
  color: var(--text);
}

.nav-item.active {
  background: var(--panel);
  color: var(--text);
  font-weight: 600;
}

.nav-ico {
  color: var(--accent);
}

.nav-count {
  margin-left: auto;
  font-size: 11px;
  color: var(--faint);
}

.side-tip {
  margin-top: auto;
  display: flex;
  flex-direction: column;
  gap: 5px;
  padding: 10px;
  border: 1px solid var(--border);
  border-radius: 12px;
  background: var(--panel);
}

.side-tip-title {
  font-size: 11px;
  color: var(--faint);
}

.side-code {
  font-family: Consolas, monospace;
  font-size: 12px;
  color: var(--text);
  background: var(--bg2);
  border: 1px solid var(--border);
  border-radius: 6px;
  padding: 2px 6px;
}

.main {
  display: flex;
  flex-direction: column;
  min-width: 0;
  overflow: hidden;
}

.topbar {
  display: flex;
  gap: 10px;
  padding: 14px 18px;
  border-bottom: 1px solid var(--border);
}

.search {
  flex: 1;
  padding: 9px 12px;
}

.content {
  flex: 1;
  overflow-y: auto;
  padding: 16px 18px 24px;
}

.group {
  margin-bottom: 14px;
}

.group-title {
  font-size: 11px;
  color: var(--faint);
  font-weight: 600;
  margin: 6px 0 6px 4px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 10px 12px;
  border: 1px solid var(--border);
  background: var(--panel);
  border-radius: 12px;
  margin-bottom: 6px;
}

.row-main {
  flex: 1;
  min-width: 0;
}

.row-name {
  font-weight: 600;
  font-size: 14px;
}

.star {
  color: var(--warn);
  margin-right: 4px;
}

.row-desc {
  margin-left: 8px;
  font-weight: 400;
  font-size: 12px;
  color: var(--faint);
}

.row-lines {
  display: flex;
  gap: 14px;
  margin-top: 3px;
  font-size: 11.5px;
  min-width: 0;
}

.row-lines .mono {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  max-width: 46%;
}

.dim {
  color: var(--faint);
}

.cmd {
  color: var(--accent2);
}

.row-actions {
  display: flex;
  gap: 2px;
  flex-wrap: wrap;
  justify-content: flex-end;
}

.empty {
  height: 70%;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 6px;
  text-align: center;
  color: var(--muted);
}

.empty-glyph {
  font-family: Consolas, monospace;
  font-size: 40px;
  font-weight: 700;
  color: var(--accent);
  background: var(--panel);
  border: 1px solid var(--border);
  border-radius: 16px;
  padding: 4px 18px;
}

.empty h2 {
  margin: 8px 0 0;
  font-size: 17px;
  color: var(--text);
}

.empty p {
  margin: 0 0 10px;
  font-size: 13px;
}

.settings {
  overflow-y: auto;
  padding: 20px 22px 28px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.settings h1 {
  margin: 0;
  font-size: 19px;
}

.panel {
  border: 1px solid var(--border);
  background: var(--panel);
  border-radius: 12px;
  padding: 14px 16px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.panel h2 {
  margin: 0;
  font-size: 14px;
}

.muted {
  margin: 0;
  color: var(--muted);
  font-size: 12.5px;
}

.choice-row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.choice {
  display: flex;
  flex-direction: column;
  gap: 2px;
  text-align: left;
  padding: 10px 12px;
  border: 1px solid var(--border);
  background: var(--bg2);
  border-radius: 10px;
  cursor: pointer;
}

.choice span {
  font-size: 11.5px;
  color: var(--muted);
}

.choice.active {
  border-color: var(--accent);
}

.check {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 12.5px;
  color: var(--muted);
}

.row-inline {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 12.5px;
  color: var(--muted);
}

.input.small {
  width: 180px;
  padding: 5px 8px;
}

.kv {
  display: flex;
  gap: 10px;
  font-size: 12px;
  color: var(--muted);
  align-items: baseline;
}

.kv > span {
  width: 110px;
  color: var(--faint);
}

.kv code {
  font-size: 11.5px;
  word-break: break-all;
}

.ok {
  color: var(--ok);
}

.warn {
  color: var(--warn);
}

.overlay {
  position: fixed;
  inset: 0;
  background: rgba(0, 0, 0, 0.55);
  display: grid;
  place-items: center;
  padding: 20px;
  z-index: 20;
}

.dialog {
  width: min(520px, 100%);
  max-height: 86vh;
  overflow-y: auto;
  background: var(--panel);
  border: 1px solid var(--border2);
  border-radius: 14px;
  padding: 18px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.dialog h2 {
  margin: 0 0 4px;
  font-size: 16px;
}

.dialog label {
  display: flex;
  flex-direction: column;
  gap: 5px;
  font-size: 12px;
  color: var(--muted);
}

.with-btn {
  display: flex;
  gap: 8px;
}

.with-btn .input {
  flex: 1;
}

.dialog-foot {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  margin-top: 6px;
}

.error {
  margin: 0;
  color: var(--danger);
  font-size: 12.5px;
}

.toast {
  position: fixed;
  right: 20px;
  bottom: 20px;
  background: var(--panel);
  border: 1px solid var(--border2);
  border-radius: 10px;
  padding: 9px 14px;
  font-size: 13px;
  z-index: 30;
}

.toast.err {
  border-color: var(--danger);
  color: var(--danger);
}
</style>
