import {requestShareService} from "./sharing.mjs";
import {localizedMessage, onLanguageChange, t} from "./windows-ui.mjs";
import {openCloudSetup} from "./cloud-setup.mjs";

const get = id => document.getElementById(id);
const dialog = get("share-settings");
const form = get("share-settings-form");
const endpoint = get("share-settings-url");
const viewer = get("share-settings-viewer");
const token = get("share-settings-token");
const current = get("share-settings-current");
const message = localizedMessage(get("share-settings-status"));
const close = get("share-settings-close");
const test = get("share-settings-test");
const save = get("share-settings-save");
const auto = get("share-settings-auto");
let busy = false;
let done;
let savedEndpoint;

export function loadShareSettings() {
  return requestShareService("/share-settings");
}

function renderSavedWorker() {
  if (savedEndpoint === undefined) return;
  current.textContent = savedEndpoint ? t("share_settings_in_use", savedEndpoint) : t("share_settings_not_connected");
  token.placeholder = savedEndpoint ? t("share_settings_existing_token") : "";
}

function showSettings(settings) {
  savedEndpoint = settings.endpoint;
  endpoint.value = savedEndpoint ?? "";
  viewer.value = settings.viewer ?? "";
  renderSavedWorker();
}

onLanguageChange(renderSavedWorker);

function setBusy(value) {
  busy = endpoint.disabled = token.disabled = viewer.disabled = close.disabled = test.disabled = save.disabled = auto.disabled = value;
}

export async function openShareSettings(afterSave, knownSettings) {
  if (dialog.open) return;
  done = afterSave;
  savedEndpoint = undefined;
  token.placeholder = "";
  endpoint.value = token.value = viewer.value = current.textContent = "";
  message();
  dialog.showModal();
  setBusy(true);
  try {
    showSettings(knownSettings ?? await loadShareSettings());
  } catch {
    message("share_settings_load_failed", true);
  } finally {
    setBusy(false);
    endpoint.focus();
  }
}

async function check(shouldSave) {
  if (busy) return;
  setBusy(true);
  message("share_settings_testing");
  try {
    const settings = await requestShareService(shouldSave ? "/share-settings" : "/share-settings/test", {
      method: "POST", headers: {"Content-Type": "application/json"},
      body: JSON.stringify({endpoint: endpoint.value, token: token.value, viewer: viewer.value})
    });
    if (shouldSave) {
      saved(settings);
    } else {
      message("share_settings_works");
    }
  } catch (error) {
    const messages = ["share_settings_invalid_url", "share_settings_invalid_token", "share_settings_worker_mismatch",
      "share_settings_token_rejected", "share_settings_connection_failed", "share_settings_write_failed",
      "share_settings_viewer_invalid", "share_viewer_unavailable"];
    message(messages.includes(error.message) ? error.message : "share_settings_connection_failed", true);
  } finally {
    setBusy(false);
  }
}

function saved(settings, automatic = false) {
  token.value = "";
  showSettings(settings);
  if (automatic) message("cloud_setup_saved", false, settings.viewer);
  else message("share_settings_saved");
  if (done) {
    const next = done;
    dialog.close();
    next();
  }
}

auto.addEventListener("click", () => openCloudSetup(settings => saved(settings, true)));
close.addEventListener("click", () => dialog.close());
test.addEventListener("click", () => void check(false));
form.addEventListener("submit", event => {
  event.preventDefault();
  void check(true);
});
dialog.addEventListener("cancel", event => {
  if (busy) event.preventDefault();
});
dialog.addEventListener("close", () => {
  token.value = "";
  done = undefined;
});
