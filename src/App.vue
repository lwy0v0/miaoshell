<script setup lang="ts">
import { computed, nextTick, onMounted, ref } from "vue";
import { listen } from "@tauri-apps/api/event";
import TerminalPane from "./components/TerminalPane.vue";
import * as api from "./api";
import { defaultSettings, emptyEntry } from "./types";
import type { AppInfo, Entry, Settings } from "./types";

interface TermTab {
  id: string;
  title: string;
  exited: boolean;
}

const tabs = ref<TermTab[]>([]);
const activeId = ref("");
let terminalSeq = 0;

const entries = ref<Entry[]>([]);
const settings = ref<Settings>({ ...defaultSettings });
const info = ref<AppInfo | null>(null);
const query = ref("");
const toast = ref<{ text: string; kind: "ok" | "err" } | null>(null);
let toastTimer: number | undefined;

const settingsOpen = ref(false);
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
  if (!tabs.value.length) await newTerminal();
}

async function newTerminal(shell?: string, dir?: string, command?: string, title?: string) {
  try {
    const id = await api.ptySpawn({
      shell: shell || settings.value.shell || "powershell",
      dir: dir || "",
      command: command || "",
      cols: 100,
      rows: 30,
    });
    terminalSeq += 1;
    tabs.value.push({ id, title: title || `终端 ${terminalSeq}`, exited: false });
    activeId.value = id;
  } catch (err) {
    notify(String(err), "err");
  }
}

async function closeTab(id: string) {
  void api.ptyClose(id).catch(() => undefined);
  tabs.value = tabs.value.filter((t) => t.id !== id);
  if (activeId.value === id) {
    activeId.value = tabs.value[0]?.id ?? "";
  }
  if (!tabs.value.length) await newTerminal();
}

async function runEntryInTab(e: Entry) {
  await newTerminal(e.shell || settings.value.shell, e.dir, e.command, e.name);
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
  } else if (e.key === "Escape") {
    if (showForm.value) closeForm();
    else if (settingsOpen.value) settingsOpen.value = false;
  }
}

onMounted(() => {
  window.addEventListener("keydown", onKey);
  void listen<{ id: string }>("pty-exit", (event) => {
    const tab = tabs.value.find((t) => t.id === event.payload.id);
    if (tab) tab.exited = true;
  });
  void boot();
});
</script>

<template>
  <div class="app">
    <main class="main">
      <header class="tabbar">
        <div
          v-for="t in tabs"
          :key="t.id"
          class="tab"
          :class="{ active: t.id === activeId }"
          @click="activeId = t.id"
        >
          <span class="tab-dot" :class="{ dead: t.exited }"></span>
          <span class="tab-title">{{ t.title }}</span>
          <button class="tab-x" title="关闭" @click.stop="closeTab(t.id)">✕</button>
        </div>
        <button class="tab-new" title="新终端" @click="newTerminal()">＋</button>
        <div class="tab-spacer"></div>
        <button class="btn ghost sm" @click="settingsOpen = true">⚙ 设置</button>
      </header>

      <div class="term-area">
        <TerminalPane
          v-for="t in tabs"
          v-show="t.id === activeId"
          :key="t.id"
          :session-id="t.id"
          :active="t.id === activeId"
        />
      </div>
    </main>

    <aside class="side">
      <div class="side-head">
        <input v-model="query" class="input search" placeholder="搜索启动项…" />
        <button class="btn primary sm" title="新建启动项" @click="openCreate">＋</button>
      </div>

      <div class="quick">
        <div v-if="!grouped.length" class="side-empty">
          {{ entries.length ? "没有匹配项" : "还没有启动项，点 ＋ 新建" }}
        </div>
        <div v-for="g in grouped" :key="g.name" class="group">
          <div class="group-title">{{ g.name }}</div>
          <div v-for="e in g.items" :key="e.id" class="qrow" @click="runEntryInTab(e)">
            <div class="qmain">
              <div class="qname">
                <span v-if="e.pin" class="star">★</span>{{ e.name }}
              </div>
              <div class="qdir mono">{{ e.dir }}</div>
              <div v-if="e.command" class="qcmd mono">{{ e.command }}</div>
            </div>
            <div class="qbtns">
              <button class="qb" title="在终端里运行" @click.stop="runEntryInTab(e)">▶</button>
              <button class="qb" title="编辑" @click.stop="openEdit(e)">✎</button>
              <button class="qb" title="打开目录" @click.stop="openDir(e)">📁</button>
              <button class="qb" title="置顶" @click.stop="togglePin(e)">★</button>
              <button class="qb danger" title="删除" @click.stop="removeEntry(e)">✕</button>
            </div>
          </div>
        </div>
      </div>

      <div class="term-list">
        <div class="group-title">终端列表</div>
        <div
          v-for="(t, i) in tabs"
          :key="t.id"
          class="trow"
          :class="{ active: t.id === activeId }"
          @click="activeId = t.id"
        >
          <span class="tnum">{{ i + 1 }}</span>
          <span class="tname">{{ t.title }}</span>
          <span v-if="t.exited" class="tdead">已退出</span>
          <button class="qb danger" title="关闭" @click.stop="closeTab(t.id)">✕</button>
        </div>
        <button class="btn ghost sm newtab" @click="newTerminal()">＋ 新终端</button>
      </div>
    </aside>

    <div v-if="showForm" class="overlay" @mousedown.self="closeForm">
      <form class="dialog" @submit.prevent="submitForm">
        <h2>{{ editingId ? "编辑启动项" : "新建启动项" }}</h2>

        <label>名称 *<input ref="nameEl" v-model="form.name" class="input" placeholder="不含空格，例如 ms" /></label>
        <label>分类<input v-model="form.category" class="input" placeholder="右侧按它分组，一般填项目名" /></label>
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

    <div v-if="settingsOpen" class="overlay" @mousedown.self="settingsOpen = false">
      <div class="dialog settings">
        <h2>设置</h2>

        <div class="panel">
          <h3>新终端默认 Shell</h3>
          <div class="choice-row">
            <button class="choice" :class="{ active: settings.shell === 'powershell' }"
                    @click="updateSettings({ shell: 'powershell' })"><b>PowerShell</b><span>powershell.exe</span></button>
            <button class="choice" :class="{ active: settings.shell === 'pwsh' }"
                    @click="updateSettings({ shell: 'pwsh' })"><b>pwsh</b><span>PowerShell 7+</span></button>
            <button class="choice" :class="{ active: settings.shell === 'cmd' }"
                    @click="updateSettings({ shell: 'cmd' })"><b>CMD</b><span>cmd.exe</span></button>
          </div>
        </div>

        <div class="panel">
          <h3>外观</h3>
          <div class="choice-row">
            <button class="choice" :class="{ active: settings.theme !== 'light' }"
                    @click="updateSettings({ theme: 'dark' })"><b>深色</b><span>默认</span></button>
            <button class="choice" :class="{ active: settings.theme === 'light' }"
                    @click="updateSettings({ theme: 'light' })"><b>浅色</b><span>亮色界面</span></button>
          </div>
        </div>

        <div class="panel">
          <h3>PowerShell 集成</h3>
          <p class="muted">装好后在任意 PowerShell 里执行 <code>ms 名称</code>，就在当前窗口 cd 并运行命令。</p>
          <div class="kv"><span>状态</span><b :class="info?.shell_installed ? 'ok' : 'warn'">{{ info?.shell_installed ? "已安装" : "未安装" }}</b></div>
          <div class="kv"><span>shell 脚本</span><code>{{ info?.shell_script || "-" }}</code></div>
          <div class="kv"><span>PowerShell 配置</span><code>{{ info?.profile || "-" }}</code></div>
          <button class="btn primary" @click="installShell">{{ info?.shell_installed ? "重新安装集成" : "安装集成" }}</button>
        </div>

        <div class="panel">
          <h3>数据</h3>
          <div class="kv"><span>启动项文件</span><code>{{ info?.data_file || "-" }}</code></div>
          <div class="kv"><span>程序路径</span><code>{{ info?.exe || "-" }}</code></div>
          <button class="btn" @click="revealData">打开数据目录</button>
        </div>

        <div class="dialog-foot">
          <button class="btn primary" @click="settingsOpen = false">完成</button>
        </div>
      </div>
    </div>

    <div v-if="toast" class="toast" :class="toast.kind">{{ toast.text }}</div>
  </div>
</template>

<style scoped>
.app {
  display: grid;
  grid-template-columns: 1fr 300px;
  height: 100vh;
  overflow: hidden;
}

.main {
  display: flex;
  flex-direction: column;
  min-width: 0;
  background: #0d1117;
}

.tabbar {
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 6px 8px;
  background: var(--bg2);
  border-bottom: 1px solid var(--border);
}

.tab {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 5px 8px 5px 10px;
  border-radius: 8px 8px 0 0;
  color: var(--muted);
  cursor: pointer;
  max-width: 200px;
  border: 1px solid transparent;
  border-bottom: none;
  font-size: 12.5px;
}

.tab:hover {
  background: var(--panel);
}

.tab.active {
  background: #0d1117;
  color: var(--text);
  border-color: var(--border);
}

.tab-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--ok);
  flex: none;
}

.tab-dot.dead {
  background: var(--faint);
}

.tab-title {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.tab-x {
  border: 0;
  background: transparent;
  color: var(--faint);
  cursor: pointer;
  padding: 0 3px;
  font-size: 11px;
}

.tab-x:hover {
  color: var(--danger);
}

.tab-new {
  border: 0;
  background: transparent;
  color: var(--muted);
  font-size: 16px;
  cursor: pointer;
  padding: 0 8px;
}

.tab-new:hover {
  color: var(--text);
}

.tab-spacer {
  flex: 1;
}

.term-area {
  flex: 1;
  min-height: 0;
  overflow: hidden;
  background: #0d1117;
}

.side {
  display: flex;
  flex-direction: column;
  min-height: 0;
  background: var(--bg2);
  border-left: 1px solid var(--border);
}

.side-head {
  display: flex;
  gap: 6px;
  padding: 10px 10px 8px;
  border-bottom: 1px solid var(--border);
}

.search {
  flex: 1;
  padding: 6px 9px;
  font-size: 12.5px;
}

.quick {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 8px 8px 10px;
}

.side-empty {
  color: var(--faint);
  font-size: 12px;
  padding: 12px 6px;
}

.group {
  margin-bottom: 10px;
}

.group-title {
  font-size: 11px;
  color: var(--faint);
  font-weight: 600;
  margin: 4px 0 5px 4px;
}

.qrow {
  display: flex;
  gap: 6px;
  padding: 7px 8px;
  border: 1px solid var(--border);
  background: var(--panel);
  border-radius: 9px;
  margin-bottom: 5px;
  cursor: pointer;
}

.qrow:hover {
  border-color: var(--border2);
}

.qmain {
  flex: 1;
  min-width: 0;
}

.qname {
  font-weight: 600;
  font-size: 13px;
}

.star {
  color: var(--warn);
  margin-right: 3px;
}

.qdir,
.qcmd {
  font-size: 11px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.qdir {
  color: var(--faint);
  margin-top: 2px;
}

.qcmd {
  color: var(--accent2);
  margin-top: 1px;
}

.qbtns {
  display: flex;
  flex-direction: column;
  gap: 1px;
}

.qb {
  border: 0;
  background: transparent;
  color: var(--faint);
  cursor: pointer;
  font-size: 11px;
  line-height: 1.4;
  padding: 0 3px;
}

.qb:hover {
  color: var(--text);
}

.qb.danger:hover {
  color: var(--danger);
}

.term-list {
  border-top: 1px solid var(--border);
  padding: 8px 8px 10px;
  max-height: 40%;
  overflow-y: auto;
}

.trow {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 5px 7px;
  border-radius: 7px;
  cursor: pointer;
  font-size: 12px;
  color: var(--muted);
}

.trow:hover {
  background: var(--panel);
}

.trow.active {
  background: var(--panel);
  color: var(--text);
}

.tnum {
  color: var(--faint);
  font-size: 11px;
  width: 14px;
}

.tname {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.tdead {
  font-size: 10px;
  color: var(--faint);
}

.newtab {
  margin-top: 4px;
  font-size: 12px;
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

.dialog.settings {
  width: min(560px, 100%);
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

.panel {
  border: 1px solid var(--border);
  background: var(--bg2);
  border-radius: 12px;
  padding: 12px 14px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.panel h3 {
  margin: 0;
  font-size: 13px;
}

.muted {
  margin: 0;
  color: var(--muted);
  font-size: 12px;
}

.choice-row {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 8px;
}

.choice {
  display: flex;
  flex-direction: column;
  gap: 2px;
  text-align: left;
  padding: 8px 10px;
  border: 1px solid var(--border);
  background: var(--panel);
  border-radius: 9px;
  cursor: pointer;
}

.choice span {
  font-size: 11px;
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

.toast {
  position: fixed;
  right: 320px;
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
