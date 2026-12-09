import {readFile, writeFile} from "node:fs/promises";
import {viewer, viewStyle, viewScript} from "./viewer.mjs";

const [output] = process.argv.slice(2);
if (!output) throw new Error("Provide the destination for the bundled Worker module.");

const source = await readFile(new URL("./worker.mjs", import.meta.url), "utf8");
const separator = 'import {viewer, viewStyle, viewScript} from "./viewer.mjs";';
if (!source.startsWith(separator)) throw new Error("The Worker viewer import has changed.");
const assets = Object.entries({viewer, viewStyle, viewScript})
  .map(([name, value]) => "const " + name + " = " + JSON.stringify(value) + ";")
  .join("\n");
await writeFile(output, assets + source.slice(separator.length));
