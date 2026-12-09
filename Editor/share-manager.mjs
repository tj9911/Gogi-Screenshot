import {formatDate, host, localizedMessage, onLanguageChange, t} from "./windows-ui.mjs";
import {requestShareService} from "./sharing.mjs";

const get = id => document.getElementById(id);
const manager = get("share-manager");
const history = get("share-history");
const empty = get("share-empty");
const close = get("share-manager-close");
const input = get("share-revoke-link");
const message = localizedMessage(get("share-manager-status"));
const existing = get("share-revoke-existing");
let busy = false;
let items;

function actionButton(key, action, type) {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = t(key);
  button.dataset.action = type;
  button.addEventListener("click", action);
  return button;
}

async function reloadHistory() {
  items = await requestShareService("/share-history");
  renderHistory();
}

function renderHistory() {
  history.replaceChildren(...items.map(item => {
    const row = document.createElement("li");
    row.dataset.shareId = item.id;
    const detail = document.createElement("div");
    const time = document.createElement("strong");
    time.textContent = formatDate(item.createdAt * 1000);
    const label = document.createElement("span");
    label.textContent = !item.confirmed ? t("share_unconfirmed") :
      item.expiresAt === null ? t("share_no_expiry") : t("share_expires_at", formatDate(item.expiresAt * 1000));
    detail.append(time, label);
    const actions = document.createElement("div");
    actions.className = "actions";
    const link = item.shortLink ?? item.link;
    if (item.confirmed) {
      actions.append(actionButton("share_button", () => {
        host.postMessage("copy-share:" + link);
      }, "copy"));
    }
    actions.append(actionButton("share_revoke", () => void revoke(link), "revoke"));
    row.append(detail, actions);
    return row;
  }));
  empty.hidden = items.length !== 0;
}

onLanguageChange(() => {
  if (manager.open && items) {
    renderHistory();
    setBusy(busy);
  }
});

function setBusy(value) {
  busy = close.disabled = input.disabled = existing.disabled = value;
  for (const button of history.querySelectorAll("button")) button.disabled = value;
}

async function revoke(link) {
  if (busy) return;
  setBusy(true);
  message("share_revoking");
  try {
    await requestShareService("/share-revoke", {method: "POST", body: link});
    input.value = "";
    await reloadHistory();
    message("share_revoked");
  } catch (error) {
    const known = ["share_invalid_link", "share_revoke_failed", "share_unconfigured"];
    message(known.includes(error.message) ? error.message : "share_revoke_failed", true);
  } finally {
    setBusy(false);
  }
}

export async function openShareManager() {
  if (manager.open) return;
  items = undefined;
  input.value = "";
  history.replaceChildren();
  empty.hidden = true;
  manager.showModal();
  message("share_history_loading");
  setBusy(true);
  try {
    await reloadHistory();
    message();
  } catch {
    message("share_history_failed", true);
  } finally {
    setBusy(false);
  }
}

export function handleManagerCopy(type) {
  if (!manager.open) return false;
  if (type === "share-copied") message("share_manager_copied");
  else if (type === "share-closed-link") message("share_closed_link", true);
  else message("share_manager_copy_failed", true);
  return true;
}

close.addEventListener("click", () => manager.close());
get("share-revoke-form").addEventListener("submit", event => {
  event.preventDefault();
  void revoke(input.value);
});
manager.addEventListener("cancel", event => {
  if (busy) event.preventDefault();
});
