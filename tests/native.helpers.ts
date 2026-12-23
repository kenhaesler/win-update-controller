import type { Page } from "@playwright/test";
import { demoScan, demoStatus } from "../src/demo";

/** Replies per helper command: a value, `{ fail }` to reject, or `{ hold }` to wait for `release`. */
export async function mockNative(page: Page, { replies = {}, cached = demoScan as unknown }: { replies?: Record<string, unknown>; cached?: unknown } = {}) {
  await page.addInitScript(({ replies, cached }) => {
    const state = window as any;
    state.isTauri = true; state.calls = []; state.replies = replies; state.held = []; state.appWindow = { is_visible: true, is_minimized: false };
    state.release = () => state.held.splice(0).forEach((resume: () => void) => resume());
    state.__TAURI_EVENT_PLUGIN_INTERNALS__ = { unregisterListener: () => {} };
    if (cached && !localStorage.getItem("update-controller.scan.v1")) localStorage.setItem("update-controller.scan.v1", JSON.stringify(cached));
    state.__TAURI_INTERNALS__ = { metadata: { currentWindow: { label: "main" }, currentWebview: { windowLabel: "main", label: "main" } }, transformCallback: () => 1, unregisterCallback: () => {}, invoke: async (cmd: string, args: any) => {
      if (cmd.startsWith("plugin:window|is_")) return state.appWindow[cmd.slice("plugin:window|".length)];
      if (cmd !== "windows_request") return 1;
      const { command, url } = args.request; state.calls.push(command);
      let reply = state.replies[url ? `${command} ${url}` : command];
      if (reply?.hold) { await new Promise<void>(resume => state.held.push(resume)); reply = reply.hold; }
      if (reply === undefined) throw Error("Unexpected command: " + command);
      if (reply?.fail) throw Error(reply.fail);
      return structuredClone(reply);
    } };
  }, { cached, replies: { status: demoStatus, driverRules: [], appRelease: { version: "0.1.0" }, history: { entries: [], lastOperation: null }, ...replies } });
}
export const setReply = (page: Page, command: string, reply: unknown) =>
  page.evaluate(([command, reply]) => { (window as any).replies[command as string] = reply; }, [command, reply] as const);
export const calls = (page: Page): Promise<string[]> => page.evaluate(() => (window as any).calls);
