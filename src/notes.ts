import { invoke } from "@tauri-apps/api/core";
import { officialLink } from "./api";
import { notesPrefix } from "./storage";
import type { UpdatePackage } from "./types";
export interface Notes {
  source: string; retrievedAt: string; title: string;
  sections: { heading: string; text: string }[]; unavailableReason: string | null; truncated?: boolean;
}
export const notesKey = (u: UpdatePackage) => `${notesPrefix}${u.id}.${u.revision}`;
export function validNotes(value: unknown): value is Notes {
  const n = value as Notes | null;
  return !!n && typeof n.source === "string" && officialLink(n.source) &&
    typeof n.retrievedAt === "string" && Number.isFinite(Date.parse(n.retrievedAt)) && typeof n.title === "string" &&
    (n.unavailableReason === null || typeof n.unavailableReason === "string") && (n.truncated === undefined || typeof n.truncated === "boolean") && Array.isArray(n.sections) &&
    n.sections.every(s => s && typeof s.heading === "string" && typeof s.text === "string");
}
export function readNotes(u: UpdatePackage): Notes | null {
  try { const n = JSON.parse(localStorage.getItem(notesKey(u)) ?? "null"); return validNotes(n) ? n : null; }
  catch { return null; }
}
export async function fetchNotes(u: UpdatePackage): Promise<Notes> {
  const urls = u.supportUrls.filter(officialLink).slice(0, 3);
  if (!urls.length) throw Error("No official Microsoft source was supplied for this package.");
  let result: Notes | undefined, failure: unknown;
  // The first link can be a general page, so keep looking for one that matches this package.
  for (const url of urls) {
    try {
      const next = await invoke<Notes>("windows_request", { request: { command: "notes", url, kbIds: u.kbIds } });
      if (!validNotes(next)) throw Error("The source reader returned incomplete notes. Open the official Microsoft page.");
      result ??= next;
      if (next.sections.length) { result = next; break; }
    } catch (e) { failure ??= e; }
  }
  if (!result) throw failure;
  try { localStorage.setItem(notesKey(u), JSON.stringify(result)); } catch { /* Display live notes without cache. */ }
  return result;
}
export function releaseHealthUrl(version: string | undefined): string {
  return version && /^\d{2}H[12]$/.test(version) ? `https://learn.microsoft.com/en-us/windows/release-health/status-windows-11-${version.toLowerCase()}` :
    "https://learn.microsoft.com/en-us/windows/release-health/";
}
