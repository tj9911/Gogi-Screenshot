import {requestShareService} from "./sharing.mjs";
import {host, localizedMessage, t} from "./windows-ui.mjs";

const get = id => document.getElementById(id);
const dialog = get("cloud-setup");
const form = get("cloud-setup-form");
const token = get("cloud-setup-token");
const accounts = get("cloud-setup-accounts");
const account = get("cloud-setup-account");
const details = get("cloud-setup-details");
const project = get("cloud-setup-project");
const submit = get("cloud-setup-submit");
const close = get("cloud-setup-close");
const browser = get("cloud-setup-browser");
const projectKey = "gogi-cloud-setup-project";
const message = localizedMessage(get("cloud-setup-status"));
const steps = ["cloud_step_account", "cloud_step_subdomain", "cloud_step_storage",
  "cloud_step_worker", "cloud_step_pages", "cloud_step_verify"];
const errors = ["cloud_setup_permissions", "cloud_setup_no_accounts", "cloud_setup_account_invalid",
  "cloud_setup_project_invalid", "cloud_setup_token_invalid", "cloud_setup_name_used", "cloud_setup_api",
  "cloud_setup_deploy_failed", "cloud_setup_pending", "cloud_setup_busy", "cloud_setup_disk", "cloud_setup_network"];
let busy = false;
let afterSetup;

function hideAccountChoice(value) {
  details.hidden = submit.hidden = value;
}

function setBusy(value) {
  busy = browser.disabled = token.disabled = accounts.disabled = account.disabled =
    project.disabled = submit.disabled = close.disabled = value;
}

function report(error) {
  if (!errors.includes(error.message)) return message("cloud_setup_network", true);
  const step = steps.includes(error.step) ? () => t(error.step) : () => t("cloud_setup_title");
  if (error.message === "cloud_setup_api") {
    if (Number.isInteger(error.code)) message("cloud_setup_api_code", true, step, error.code);
    else message("cloud_setup_api", true, step);
  } else {
    message(error.message, true, step);
  }
}

function send(path, data) {
  return requestShareService("/cloud-setup/" + path, {
    method: "POST", headers: {"Content-Type": "application/json"},
    body: JSON.stringify({apiToken: token.value, ...data})
  });
}

export function openCloudSetup(callback) {
  if (dialog.open) return;
  afterSetup = callback;
  token.value = "";
  account.replaceChildren();
  let previous;
  try { previous = localStorage.getItem(projectKey); } catch {}
  project.value = previous ??
    ("gogi-" + Array.from(crypto.getRandomValues(new Uint8Array(3)), b => b.toString(16).padStart(2, "0")).join(""));
  hideAccountChoice(true);
  message();
  dialog.showModal();
}

browser.addEventListener("click", () => host.postMessage("open-cloudflare-api-tokens"));
token.addEventListener("input", () => {
  account.replaceChildren();
  hideAccountChoice(true);
  message();
});
accounts.addEventListener("click", async () => {
  if (busy || !token.reportValidity()) return;
  setBusy(true);
  hideAccountChoice(true);
  message("cloud_step_account");
  try {
    const values = await send("accounts");
    account.replaceChildren(...values.map(item => new Option(item.name, item.id)));
    // Require a deliberate account selection when the token can manage several accounts.
    if (values.length > 1) account.selectedIndex = -1;
    hideAccountChoice(false);
    message();
  } catch (error) { report(error); }
  finally {
    setBusy(false);
    if (!details.hidden) account.focus();
  }
});
form.addEventListener("submit", async event => {
  event.preventDefault();
  if (busy || details.hidden || !form.reportValidity()) return;
  setBusy(true);
  message("cloud_step_account");
  try { localStorage.setItem(projectKey, project.value); } catch {}
  try {
    const settings = await send("run", {accountId: account.value, project: project.value});
    const callback = afterSetup;
    token.value = "";
    dialog.close();
    callback?.(settings);
  } catch (error) { report(error); }
  finally { setBusy(false); }
});

host.addEventListener("message", ({data: {type, value}}) => {
  if (!dialog.open) return;
  if (type === "cloud-setup-progress" && steps.includes(value)) message(value);
  else if (type === "cloud-setup-browser-error") message("cloud_setup_browser_error", true);
});
close.addEventListener("click", () => dialog.close());
dialog.addEventListener("cancel", event => {
  if (busy) event.preventDefault();
});
dialog.addEventListener("close", () => {
  afterSetup = undefined;
  token.value = "";
  account.replaceChildren();
  hideAccountChoice(true);
});
