const languages = ["en", "th", "ko"];
const windowsLanguage = navigator.language.toLowerCase().split("-")[0];
const languageKey = "gogi-ui-language";
const changes = new EventTarget();
const catalogs = new Map(await Promise.all(languages.map(async language => {
  const response = await fetch("./_locales/" + language + "/messages.json");
  return [language, await response.json()];
})));
let preference;
let labels;
let dateTime;

function normalize(value) {
  return catalogs.has(value) ? value : "system";
}

function applyLanguage(value) {
  preference = normalize(value);
  const language = preference === "system"
    ? (catalogs.has(windowsLanguage) ? windowsLanguage : "en")
    : preference;
  labels = catalogs.get(language);
  dateTime = new Intl.DateTimeFormat(language, {dateStyle: "medium", timeStyle: "short"});
  document.documentElement.lang = language;
  for (const node of document.querySelectorAll("[data-i18n]")) node.textContent = t(node.dataset.i18n);
  for (const [data, attribute] of Object.entries({aria: "aria-label", title: "title", alt: "alt", placeholder: "placeholder"})) {
    const key = "data-i18n-" + data;
    for (const node of document.querySelectorAll("[" + key + "]")) node.setAttribute(attribute, t(node.getAttribute(key)));
  }
  changes.dispatchEvent(new Event("change"));
}

export function t(key, ...values) {
  const label = labels[key];
  if (!label) return key;
  return label.message.replace(/\$(\w+)\$/g, (_, name) => {
    const position = Number(label.placeholders[name].content.slice(1)) - 1;
    return values[position];
  });
}

export function languagePreference() {
  return preference;
}

export function setLanguage(value) {
  const selected = normalize(value);
  localStorage.setItem(languageKey, selected);
  applyLanguage(selected);
}

export function onLanguageChange(listener) {
  changes.addEventListener("change", listener);
}

export function formatDate(timestamp) {
  return dateTime.format(timestamp);
}

export function localizedMessage(element) {
  let key, values = [];
  const render = () => {
    element.textContent = key ? t(key, ...values.map(value => typeof value === "function" ? value() : value)) : "";
  };
  onLanguageChange(render);
  return (nextKey, error = false, ...nextValues) => {
    key = nextKey;
    values = nextValues;
    render();
    element.classList.toggle("error", error);
  };
}

let storedLanguage;
try { storedLanguage = localStorage.getItem(languageKey); } catch {}
applyLanguage(storedLanguage);
window.addEventListener("storage", event => {
  if (event.storageArea === localStorage && (event.key === languageKey || event.key === null)) {
    applyLanguage(event.newValue);
  }
});

export const host = window.chrome.webview;
