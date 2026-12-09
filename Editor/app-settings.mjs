import {host, languagePreference, localizedMessage, onLanguageChange, setLanguage, t} from "./windows-ui.mjs";
import {requestShareService} from "./sharing.mjs";
import {openShareSettings} from "./share-settings.mjs";
import {openShareManager} from "./share-manager.mjs";

const get = id => document.getElementById(id);
const settings = get("app-settings");
const shortcutDialog = get("shortcut-settings");
const message = localizedMessage(get("shortcut-settings-status"));
const languageMessage = localizedMessage(get("language-status"));
const language = get("settings-language");
const save = get("shortcut-settings-save");
const close = get("shortcut-settings-close");
const fields = {instant: get("shortcut-instant"), select: get("shortcut-select")};
const clear = {instant: get("shortcut-clear-instant"), select: get("shortcut-clear-select")};
let keys = {instant: null, select: null};
let ready = false;
let busy = false;

export function openAppSettings() {
  if (!settings.open) settings.showModal();
}

function openSection(id, open) {
  settings.close();
  get(id).addEventListener("close", openAppSettings, {once: true});
  void open();
}

function display(binding) {
  if (!binding) return t("shortcuts_disabled");
  const parts = [];
  if (binding.modifiers & 2) parts.push("Ctrl");
  if (binding.modifiers & 1) parts.push("Alt");
  if (binding.modifiers & 4) parts.push("Shift");
  parts.push(binding.key >= 112 ? "F" + (binding.key - 111) : String.fromCharCode(binding.key));
  return parts.join(" + ");
}

function refresh() {
  close.disabled = busy;
  save.disabled = busy || !ready;
  for (const name of ["instant", "select"]) {
    fields[name].value = display(keys[name]);
    fields[name].disabled = busy || !ready;
    clear[name].disabled = busy || !ready || !keys[name];
  }
}

function record(kind, event) {
  const {code, key, ctrlKey, shiftKey, altKey, metaKey, repeat} = event;
  if (key === "Tab" || key === "Escape") return;
  event.preventDefault();
  if (busy || !ready || repeat || ["Alt", "Control", "Shift", "Meta"].includes(key)) return;
  const match = /^(?:Key([A-Z])|Digit([0-9])|F([1-9]|10|11))$/.exec(code);
  if (!match || metaKey || !(ctrlKey || altKey)) {
    message("shortcuts_invalid", true);
    return;
  }
  keys[kind] = {
    modifiers: Number(altKey) | (Number(ctrlKey) << 1) | (Number(shiftKey) << 2),
    key: match[3] ? 111 + Number(match[3]) : (match[1] ?? match[2]).charCodeAt(0)
  };
  message();
  refresh();
}

async function openShortcuts() {
  keys = {instant: null, select: null};
  ready = false;
  busy = true;
  message();
  shortcutDialog.showModal();
  refresh();
  try {
    const result = await requestShareService("/shortcut-settings");
    keys = result.keys;
    ready = true;
    if (keys.instant && !result.instantRegistered || keys.select && !result.selectRegistered) {
      message("shortcuts_conflict", true);
    }
  } catch (error) {
    message(error.message === "shortcuts_in_use" ? error.message : "shortcuts_error", true);
  } finally {
    busy = false;
    refresh();
    if (ready) fields.instant.focus();
  }
}

get("shortcut-settings-form").addEventListener("submit", async event => {
  event.preventDefault();
  if (busy || !ready) return;
  busy = true;
  refresh();
  try {
    const result = await requestShareService("/shortcut-settings", {
      method: "POST", headers: {"Content-Type": "application/json"}, body: JSON.stringify(keys)
    });
    keys = result.keys;
    message("shortcuts_saved");
  } catch (error) {
    const errors = ["shortcuts_in_use", "shortcuts_invalid", "shortcuts_duplicate", "shortcuts_conflict"];
    message(errors.includes(error.message) ? error.message : "shortcuts_error", true);
  } finally {
    busy = false;
    refresh();
  }
});

for (const kind of ["instant", "select"]) {
  fields[kind].addEventListener("keydown", event => record(kind, event));
  clear[kind].addEventListener("click", () => {
    keys[kind] = null;
    fields[kind].focus();
    message();
    refresh();
  });
}

close.addEventListener("click", () => shortcutDialog.close());
language.value = languagePreference();
language.addEventListener("change", () => {
  try {
    setLanguage(language.value);
    languageMessage();
  } catch {
    language.value = languagePreference();
    languageMessage("language_save_failed", true);
  }
});
onLanguageChange(() => {
  language.value = languagePreference();
  refresh();
});
shortcutDialog.addEventListener("cancel", event => {
  if (busy) event.preventDefault();
});
shortcutDialog.addEventListener("close", () => host.postMessage("shortcut-settings-closed"));
for (const id of ["settings-home", "settings-editor"]) get(id).addEventListener("click", openAppSettings);
get("settings-close").addEventListener("click", () => settings.close());
get("settings-shortcuts").addEventListener("click", () => openSection("shortcut-settings", openShortcuts));
get("settings-cloudflare").addEventListener("click", () => openSection("share-settings", openShareSettings));
get("settings-links").addEventListener("click", () => openSection("share-manager", openShareManager));
