#!/usr/bin/env node
// MCP-сервер для People Playground: переводит вызовы инструментов агента в команды плагина PPGBridge.
import net from "node:net";
import { readFileSync } from "node:fs";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { z } from "zod";

const HOST = process.env.PPG_HOST ?? "127.0.0.1";
const PORT = Number(process.env.PPG_PORT ?? 7777);
const GUIDE = readFileSync(new URL("./guide.md", import.meta.url), "utf8");

// Имя и цвет аватара по клиенту MCP, если не заданы PPG_AGENT_NAME / PPG_AGENT_COLOR
const KNOWN = {
  claude: ["Claude", "#D97757"], codex: ["Codex", "#10A37F"], gemini: ["Gemini", "#4285F4"],
  cursor: ["Cursor", "#E8E8E8"], copilot: ["Copilot", "#8957E5"], cline: ["Cline", "#F5A623"],
};

const server = new McpServer(
  { name: "ppg", version: "0.1.0" },
  { instructions: "Controls People Playground as a separate in-game player. Read the `guide` tool once before building." },
);

function identity() {
  const client = server.server.getClientVersion()?.name ?? "";
  const [name, color] = Object.entries(KNOWN).find(([k]) => client.toLowerCase().includes(k))?.[1] ?? [client || "Agent"];
  return { name: process.env.PPG_AGENT_NAME ?? name, color: process.env.PPG_AGENT_COLOR ?? color };
}

// ---------- TCP-мост к плагину ----------

class Bridge {
  socket = null;
  ready = null;
  pending = new Map();
  nextId = 1;
  buffer = "";

  connect() {
    this.ready ??= new Promise((resolve, reject) => {
      const socket = net.createConnection(PORT, HOST);
      socket.setEncoding("utf8");
      socket.on("connect", () => {
        this.socket = socket;
        this.send("hello", identity()).then(resolve, reject);
      });
      socket.on("data", (chunk) => this.receive(chunk));
      socket.on("error", (e) => reject(new Error(
        `Game is not reachable at ${HOST}:${PORT} (${e.code ?? e.message}). ` +
        "Start People Playground with BepInEx and the PPGBridge plugin, then retry.")));
      socket.on("close", () => this.reset(new Error("Connection to the game was closed")));
    }).catch((e) => { this.reset(); throw e; });
    return this.ready;
  }

  send(cmd, args = {}) {
    const id = this.nextId++;
    return new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject });
      this.socket.write(JSON.stringify({ id, cmd, args }) + "\n");
    });
  }

  async call(cmd, args = {}) {
    await this.connect();
    return this.send(cmd, args);
  }

  receive(chunk) {
    this.buffer += chunk;
    for (let i; (i = this.buffer.indexOf("\n")) >= 0;) {
      const line = this.buffer.slice(0, i);
      this.buffer = this.buffer.slice(i + 1);
      if (!line.trim()) continue;
      const msg = JSON.parse(line);
      const waiter = this.pending.get(msg.id);
      this.pending.delete(msg.id);
      if (msg.ok) waiter?.resolve(msg.result);
      else waiter?.reject(new Error(msg.error));
    }
  }

  reset(error = new Error("Disconnected")) {
    this.socket?.destroy();
    this.socket = null;
    this.ready = null;
    this.buffer = "";
    for (const w of this.pending.values()) w.reject(error);
    this.pending.clear();
  }
}

const bridge = new Bridge();

// ---------- помощники ----------

const text = (data) => ({ content: [{ type: "text", text: typeof data === "string" ? data : JSON.stringify(data) }] });

function tool(name, description, inputSchema, run) {
  server.registerTool(name, { description, inputSchema }, async (args) => {
    try {
      return await run(args ?? {});
    } catch (e) {
      return { isError: true, content: [{ type: "text", text: e.message ?? String(e) }] };
    }
  });
}

const game = (cmd, map = (a) => a) => async (a) => text(await bridge.call(cmd, map(a)));
const Pos = z.array(z.number()).length(2);
const Id = z.number().int();

// "$name" → id из шага с "as": "name", "$name.Head" → id детали/конечности
function resolve(value, named) {
  if (typeof value === "string" && value.startsWith("$")) {
    const [ref, part] = value.slice(1).split(".");
    const found = named[ref];
    if (!found) throw new Error(`Unknown reference ${value}`);
    if (!part) return found.id;
    const p = found.parts?.find((x) => x.name.toLowerCase() === part.toLowerCase());
    if (!p) throw new Error(`${ref} has no part "${part}". Parts: ${found.parts?.map((x) => x.name).join(", ") || "none"}`);
    return p.id;
  }
  if (Array.isArray(value)) return value.map((v) => resolve(v, named));
  if (value && typeof value === "object") return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, resolve(v, named)]));
  return value;
}

const decode = (s) => s
  .replace(/&#(\d+);/g, (_, n) => String.fromCharCode(n))
  .replace(/&#x([0-9a-f]+);/gi, (_, n) => String.fromCharCode(parseInt(n, 16)))
  .replace(/&nbsp;/g, " ").replace(/&quot;/g, '"').replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&amp;/g, "&");

const htmlToText = (html) => decode(html
  .replace(/<(script|style|noscript|svg)[\s\S]*?<\/\1>/gi, "")
  .replace(/<br\s*\/?>|<\/(p|div|li|h\d|tr|pre)>/gi, "\n")
  .replace(/<[^>]+>/g, ""))
  .replace(/[ \t]+/g, " ").replace(/\n\s*\n+/g, "\n").trim();

async function get(url) {
  const res = await fetch(url, { headers: { "user-agent": "Mozilla/5.0 (people-playground-mcp)" }, signal: AbortSignal.timeout(20000) });
  if (!res.ok) throw new Error(`${url}: HTTP ${res.status}`);
  return res;
}

// ---------- инструменты: восприятие ----------

tool("guide", "How to work with People Playground: coordinates, building, electricity, activation, saving. Read once before building.",
  {}, async () => text(GUIDE));

tool("game_state", "Text snapshot of the sandbox: map, user's camera view, floor height, objects (id, name, pos, size, charge, conducts, temperature, fire, frozen), people (alive, consciousness, injuries) and wires/joints.",
  {
    area: z.array(z.number()).length(4).optional().describe("Only objects inside [minX, minY, maxX, maxY]"),
    detail: z.boolean().optional().describe("Include parts of multi-part items and limbs of people with their ids"),
  }, game("scene"));

tool("look", "Screenshot. Without arguments: exactly what the user sees. With center/size: renders any area with a separate camera, the user's view does not move.",
  {
    center: Pos.optional().describe("[x, y] world point in the middle of the picture"),
    size: z.number().positive().optional().describe("Visible height in world units"),
    width: z.number().int().min(256).max(1920).optional().describe("Image width in pixels, default 1280"),
  }, async (a) => {
    const r = await bridge.call("look", a);
    return {
      content: [
        { type: "image", data: r.jpeg, mimeType: "image/jpeg" },
        { type: "text", text: `center ${JSON.stringify(r.center)}, area ${r.width} x ${r.height} world units` },
      ],
    };
  });

tool("catalog", "Search spawnable items. Returns exact names, categories and descriptions. Use before spawning.",
  {
    query: z.string().optional().describe("Part of the name or description, e.g. 'generator', 'bulb', 'metal'"),
    category: z.string().optional(),
    limit: z.number().int().positive().optional(),
  }, game("catalog"));

tool("ground", "Height of the static floor below a point.",
  { x: z.number(), y: z.number().optional().describe("Start searching downwards from this height") }, game("ground"));

// ---------- инструменты: действия ----------

tool("spawn", "Spawn one catalog item. Returns its id (and part ids for people/multi-part items).",
  {
    item: z.string().describe("Exact catalog name"),
    pos: Pos.describe("[x, y] centre of the item"),
    rotation: z.number().optional().describe("Degrees, counterclockwise"),
    flipped: z.boolean().optional(),
    frozen: z.boolean().optional().describe("Pin in place right away"),
  }, game("spawn"));

tool("build", `Run many commands in one call. Each step is {"cmd": ..., ...args, "as": "name"?}.
Commands: spawn {item,pos,rotation?,flipped?,frozen?}, wire {a,b?,type?,from?,to?}, move {id,pos,rotation?},
set {id,frozen?,fire?,temperature?,charge?,velocity?}, activate {id}, delete {ids}, say {text}, goto {pos}, time {paused?,slowMotion?}.
Use "$name" for the id of an earlier step with "as": "name" and "$name.Part" for a part/limb (e.g. "$man.Head").
Example: [{"cmd":"spawn","item":"Generator","pos":[0,1],"as":"gen"},{"cmd":"spawn","item":"Lightbulb","pos":[3,1],"as":"bulb"},
{"cmd":"wire","a":"$gen","b":"$bulb","type":"copper"},{"cmd":"activate","id":"$gen"}]`,
  {
    steps: z.array(z.looseObject({ cmd: z.string(), as: z.string().optional() })).min(1),
    stop_on_error: z.boolean().optional().describe("Default true"),
  }, async ({ steps, stop_on_error = true }) => {
    const named = {};
    const results = [];
    for (const [step, { cmd, as, ...args }] of steps.entries()) {
      try {
        const result = await bridge.call(cmd, resolve(args, named));
        if (as) named[as] = result;
        results.push({ step, cmd, as, result });
      } catch (e) {
        results.push({ step, cmd, error: e.message });
        if (stop_on_error) break;
      }
    }
    return text(results);
  });

tool("delete", "Delete objects or wires by id.", { ids: z.array(Id).min(1) }, game("delete"));

tool("clear", "Delete everything spawned in the sandbox (the map itself stays).", {}, game("clear"));

tool("move", "Teleport an object (or a whole person) so its centre is at pos. Resets its velocity.",
  { id: Id, pos: Pos, rotation: z.number().optional() }, game("move"));

tool("connect", `Connect two objects like the in-game wire tools. Types: copper (conducts electricity), rope, cable, chain,
rigid, spring, strong_spring, fixed, steel_binding, wooden_binding (rigid joints), wood_strut, heat_pipe,
activation / activation_red / activation_blue (signal wires), iv, bandage. Omit b and give "to" to attach to the background.`,
  {
    a: Id,
    b: Id.optional(),
    type: z.string().optional().describe("Default copper"),
    from: Pos.optional().describe("World point on a, default its centre"),
    to: Pos.optional().describe("World point on b (or on the background), default b's centre"),
  }, game("wire"));

tool("activate", "Use an object, the same as Activate in the in-game context menu (turns generators on, fires guns, toggles devices).",
  { id: Id }, game("activate"));

tool("set_state", "Change object state: freeze, fire, temperature (°C), electric charge, velocity. A root id applies to all parts.",
  {
    id: Id,
    frozen: z.boolean().optional(),
    fire: z.boolean().optional(),
    temperature: z.number().optional(),
    charge: z.number().optional(),
    velocity: Pos.optional(),
  }, game("set"));

tool("say", "Show a speech bubble above your avatar. Optionally fly the avatar to a point first.",
  { text: z.string().max(300), move_to: Pos.optional() }, async ({ text: t, move_to }) => {
    if (move_to) await bridge.call("goto", { pos: move_to });
    return text(await bridge.call("say", { text: t }));
  });

tool("contraptions", "Saved builds (the game's Contraptions). list; save (all spawned objects or given ids, appears in the user's catalog); load at pos.",
  {
    action: z.enum(["list", "save", "load"]),
    name: z.string().optional(),
    ids: z.array(Id).optional().describe("save: only these objects"),
    pos: Pos.optional().describe("load: where to place it, default the centre of the user's view"),
    flipped: z.boolean().optional(),
  }, async ({ action, ...a }) => text(await bridge.call({ list: "saves", save: "save", load: "load" }[action], a)));

tool("maps", "List maps or switch to another one (reloads the scene and removes all objects).",
  { action: z.enum(["list", "load"]), name: z.string().optional() },
  async ({ action, name }) => text(await bridge.call(action === "list" ? "maps" : "load_map", { name })));

tool("time", "Pause/unpause the simulation or toggle slow motion.",
  { paused: z.boolean().optional(), slow_motion: z.boolean().optional() },
  game("time", ({ paused, slow_motion }) => ({ paused, slowMotion: slow_motion })));

tool("raw", "Send any bridge command as JSON, e.g. {cmd:'scene', args:{detail:true}}. See README for the protocol.",
  { cmd: z.string(), args: z.record(z.string(), z.any()).optional() },
  async ({ cmd, args }) => text(await bridge.call(cmd, args ?? {})));

// ---------- инструменты: интернет ----------

tool("release_notes", "Latest official People Playground announcements and patch notes from Steam.",
  { count: z.number().int().min(1).max(20).optional() }, async ({ count = 5 }) => {
    const res = await get(`https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid=1118200&count=${count}&maxlength=0&feeds=steam_community_announcements`);
    const items = (await res.json()).appnews.newsitems.map((n) => ({
      title: n.title,
      date: new Date(n.date * 1000).toISOString().slice(0, 10),
      url: n.url,
      text: decode(n.contents
        .replace(/\[img[^\]]*\][\s\S]*?\[\/img\]|\{STEAM_CLAN_IMAGE\}\S*/g, "")
        .replace(/\[url=[^\]]*\]([\s\S]*?)\[\/url\]/g, "$1")
        .replace(/\[\/(p|h\d|list|olist|quote)\]|\[br\]/gi, "\n")
        .replace(/\[\*\]/g, "• ")
        .replace(/\[\/?[a-z0-9]+(=[^\]]*)?\]/gi, "")
        .replace(/<[^>]+>/g, ""))
        .replace(/\n\s*\n+/g, "\n").trim().slice(0, 4000),
    }));
    return text(items);
  });

tool("web_search", "Search the web via Brave Search API (needs BRAVE_API_KEY). Use for game mechanics, wiki pages, building ideas.",
  { query: z.string(), limit: z.number().int().min(1).max(20).optional() }, async ({ query, limit = 8 }) => {
    const key = process.env.BRAVE_API_KEY;
    if (!key) return text("No BRAVE_API_KEY configured. Use your own built-in web search tool instead, then fetch_url for pages.");
    const res = await fetch(`https://api.search.brave.com/res/v1/web/search?q=${encodeURIComponent(query)}&count=${limit}`,
      { headers: { accept: "application/json", "x-subscription-token": key }, signal: AbortSignal.timeout(20000) });
    if (!res.ok) throw new Error(`Brave Search: HTTP ${res.status}`);
    const results = ((await res.json()).web?.results ?? []).map((r) => ({ title: r.title, url: r.url, snippet: htmlToText(r.description ?? "") }));
    return text(results.length ? results : "No results");
  });

tool("fetch_url", "Download a web page and return its readable text.",
  { url: z.string().url(), max_chars: z.number().int().positive().optional() }, async ({ url, max_chars = 20000 }) => {
    const res = await get(url);
    const body = await res.text();
    const out = (res.headers.get("content-type") ?? "").includes("html") ? htmlToText(body) : body;
    return text(out.length > max_chars ? out.slice(0, max_chars) + `\n…[cut, ${out.length} chars total]` : out);
  });

server.registerResource("guide", "ppg://guide", { title: "People Playground agent guide", mimeType: "text/markdown" },
  async (uri) => ({ contents: [{ uri: uri.href, text: GUIDE }] }));

await server.connect(new StdioServerTransport());
