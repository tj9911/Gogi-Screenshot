import {createHash} from "node:crypto";
import {mkdir, readFile, writeFile} from "node:fs/promises";
import {join} from "node:path";
import {viewer, viewStyle, viewScript} from "./viewer.mjs";

const [workerUrl, output] = process.argv.slice(2);
const upstream = new URL(workerUrl);
if (upstream.protocol !== "https:" || upstream.href !== upstream.origin + "/" || !output)
  throw new Error("Provide the HTTPS Worker origin and an empty deploy folder.");

const originHash = createHash("sha256").update(upstream.origin).digest("hex");
const pageHandler = await readFile(new URL("./pages-viewer.mjs", import.meta.url), "utf8");
await mkdir(output, {recursive: true});
const constants = {upstream: upstream.origin, originHash, viewer, viewStyle, viewScript};
const declarations = Object.entries(constants)
  .map(([key, value]) => "const " + key + " = " + JSON.stringify(value) + ";")
  .join("\n");
await writeFile(join(output, "_worker.js"), declarations + "\n\n" + pageHandler);
await writeFile(join(output, "index.html"), "<!doctype html><meta charset=utf-8><title>Gogi Screenshot</title><p>The share viewer is unavailable.</p>\n");
