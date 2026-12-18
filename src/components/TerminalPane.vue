<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import { Terminal } from "@xterm/xterm";
import { FitAddon } from "@xterm/addon-fit";
import "@xterm/xterm/css/xterm.css";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";

const props = defineProps<{ sessionId: string; active: boolean }>();

const host = ref<HTMLDivElement | null>(null);
let term: Terminal | null = null;
let fitAddon: FitAddon | null = null;
let unlisten: (() => void) | null = null;
let observer: ResizeObserver | null = null;

function fit() {
  if (!fitAddon || !term) return;
  try {
    fitAddon.fit();
  } catch {
    /* 容器尚未布局好时忽略 */
  }
}

onMounted(async () => {
  term = new Terminal({
    fontSize: 13,
    fontFamily: '"Cascadia Mono", Consolas, "Courier New", monospace',
    cursorBlink: true,
    allowProposedApi: true,
    theme: {
      background: "#0d1117",
      foreground: "#e6ecf3",
      cursor: "#7c5cff",
      selectionBackground: "#2f3a49",
    },
  });
  fitAddon = new FitAddon();
  term.loadAddon(fitAddon);
  if (host.value) term.open(host.value);
  fit();

  term.onData((data) => {
    void invoke("pty_write", { id: props.sessionId, data });
  });
  term.onResize(({ cols, rows }) => {
    void invoke("pty_resize", { id: props.sessionId, cols, rows });
  });

  unlisten = await listen<{ id: string; data: string }>("pty-output", (event) => {
    if (event.payload.id === props.sessionId) term?.write(event.payload.data);
  });

  observer = new ResizeObserver(() => fit());
  if (host.value) observer.observe(host.value);
});

watch(
  () => props.active,
  (active) => {
    if (active) {
      requestAnimationFrame(() => {
        fit();
        term?.focus();
      });
    }
  },
);

onBeforeUnmount(() => {
  observer?.disconnect();
  unlisten?.();
  term?.dispose();
});
</script>

<template>
  <div ref="host" class="term-host"></div>
</template>

<style scoped>
.term-host {
  width: 100%;
  height: 100%;
  padding: 6px 4px 4px 10px;
  background: #0d1117;
}
</style>
