import { test, expect, type Page } from "@playwright/test";
import { demoScan, demoStatus } from "../src/demo";
import { calls, mockNative, setReply } from "./native.helpers";

const [security, , driver] = demoScan.updates;
const downloaded = { ...demoScan, updates: demoScan.updates.map(u => ({ ...u, downloaded: true })) };
const installed = { id: "11111111-1111-1111-1111-111111111111", action: "install", state: "completed", startedAt: "2026-10-01T12:00:00Z", finishedAt: "2026-10-01T12:05:00Z",
  results: [{ id: security.id, revision: 1, title: security.title, result: "Succeeded" }], restartRequired: true, message: "Succeeded" };
const review = { updates: [downloaded.updates[0]], licenses: [], reviewToken: "test", action: "install" };
async function install(page: Page) {
  await page.getByRole("checkbox", { name: "Select Windows security update" }).check();
  await page.getByRole("button", { name: "Review installation", exact: true }).click();
  await page.getByRole("button", { name: "Install these updates", exact: true }).click();
}
const check = (page: Page) => page.getByRole("button", { name: "Check for updates", exact: true }).first().click();
const statusReads = async (page: Page) => (await calls(page)).filter(c => c === "status").length;

test("a reminder saved while an install runs survives it", async ({ page }) => {
  await mockNative(page, { cached: downloaded, replies: { review, install: { hold: installed } } });
  await page.goto("/");
  await install(page);
  await expect(page.getByText("Installing selected updates…")).toBeVisible();
  await page.getByRole("button", { name: "Read about Display driver" }).click();
  await expect(page.getByRole("heading", { name: "Display driver", exact: true })).toBeVisible();
  await page.getByLabel("Review date", { exact: true }).fill("2099-01-01");
  await page.getByRole("button", { name: "Save reminder", exact: true }).click();
  await page.evaluate(() => (window as any).release());
  await expect(page.getByRole("status")).toContainText("A restart is required");
  await expect(page.getByRole("button", { name: "Update reminder", exact: true })).toBeVisible();
  expect(await page.evaluate(() => localStorage.getItem("update-controller.review-reminders.v1"))).toContain(driver.id);
});

for (const command of ["status", "history"])
  test(`a successful install is reported even when the ${command} refresh fails`, async ({ page }) => {
    await mockNative(page, { cached: downloaded, replies: { review, install: installed } });
    await page.goto("/");
    await expect(page.getByText("Manual mode configured", { exact: true }).first()).toBeVisible();
    await setReply(page, command, { fail: "Temporarily unavailable" });
    await install(page);
    await expect(page.getByRole("status")).toContainText("A restart is required");
    await expect(page.getByRole("status")).toContainText("could not be refreshed");
    await expect(page.getByRole("alert")).toHaveCount(0);
  });

test("a policy backup overtaken by an outside change can be discarded after confirmation", async ({ page }) => {
  const drift = { ...demoStatus, manualConfigured: false, canRestore: false, policyDrift: true, conflicts: ["The manual-mode policy changed outside this app."] };
  await mockNative(page, { replies: { status: drift, discardPolicyBackup: { ...drift, policyDrift: false, conflicts: [] } } });
  await page.goto("/");
  await page.getByRole("button", { name: "Settings", exact: true }).click();
  await expect(page.getByRole("button", { name: "Enable manual mode", exact: true })).toBeDisabled();
  await page.getByRole("button", { name: "Discard saved backup", exact: true }).click();
  await expect(page.getByRole("dialog")).toContainText("current Windows policy stays as it is");
  await page.screenshot({ path: "test-results/policy-discard.png" });
  await page.getByRole("dialog").getByRole("button", { name: "Cancel", exact: true }).click();
  expect(await calls(page)).not.toContain("discardPolicyBackup");
  await page.screenshot({ path: "test-results/policy-drift.png" });
  await page.getByRole("button", { name: "Discard saved backup", exact: true }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Discard backup", exact: true }).click();
  await expect(page.getByRole("status")).toContainText("Saved backup discarded");
  await expect(page.getByRole("button", { name: "Enable manual mode", exact: true })).toBeEnabled();
  await expect(page.getByRole("button", { name: "Discard saved backup", exact: true })).toHaveCount(0);
});

test("first check marks nothing as new and counts only listed packages", async ({ page }) => {
  await mockNative(page, { cached: null, replies: { scan: { ...demoScan, updates: demoScan.updates.map(u => u === driver ? { ...u, excluded: true } : u) } } });
  await page.goto("/");
  await check(page);
  await expect(page.getByRole("status")).toContainText("Found 2 available updates");
  await expect(page.getByRole("status")).toContainText("1 excluded");
  await expect(page.getByLabel("New since previous check")).toHaveCount(0);
  await expect(page.getByText("Up to 876 MB").first()).toBeVisible();
});

test("a scan started by a driver exclusion is not labelled as cached", async ({ page }) => {
  await mockNative(page, { replies: { excludeDriver: [], scan: { ...demoScan, checkedAt: new Date().toISOString() } } });
  await page.goto("/");
  await expect(page.getByText(/Cached results/)).toBeVisible();
  await page.getByRole("button", { name: "Read about Display driver" }).click();
  await page.getByRole("button", { name: "Exclude future drivers for this ID", exact: true }).click();
  await page.getByRole("button", { name: "Save device exclusion", exact: true }).click();
  await expect(page.getByText(/Last checked/)).toBeVisible();
  await expect(page.getByText(/Cached results/)).toHaveCount(0);
});

test("a scan started from unresolved packages is not labelled as cached", async ({ page }) => {
  const operation = { ...installed, state: "uncertain", results: [{ ...installed.results[0], result: "Pending" }] };
  await mockNative(page, { cached: downloaded, replies: { history: { entries: [], lastOperation: null, operations: [operation] }, scan: { ...downloaded, checkedAt: new Date().toISOString() } } });
  await page.goto("/");
  await expect(page.getByText(/Cached results/)).toBeVisible();
  await page.getByRole("button", { name: "History", exact: true }).click();
  await page.getByRole("button", { name: "Check unresolved packages", exact: true }).click();
  await expect(page.getByText(/Last checked/)).toBeVisible();
  await expect(page.getByText(/Cached results/)).toHaveCount(0);
});

test("a status failure after a successful manual refresh is reported again", async ({ page }) => {
  await page.clock.install();
  await mockNative(page, { replies: { status: { fail: "Status unavailable" } } });
  await page.goto("/");
  await setReply(page, "status", demoStatus);
  await page.getByRole("button", { name: "Refresh control status", exact: true }).click();
  await expect(page.getByText("Manual mode configured", { exact: true }).first()).toBeVisible();
  await expect(page.getByRole("alert")).toHaveCount(0);
  await setReply(page, "status", { fail: "Status unavailable" });
  await page.clock.fastForward(60_001);
  await expect(page.getByRole("alert")).toBeVisible();
});

test.describe("west of UTC", () => {
  test.use({ timezoneId: "America/New_York" });
  test("package dates keep their calendar day", async ({ page }) => {
    await mockNative(page, { cached: { ...demoScan, updates: [{ ...security, date: "2026-12-08T00:00:00.0000000" }] } });
    await page.goto("/");
    await expect(page.locator(".detail-meta")).toContainText(/\b8\b/);
  });
});

test("a dismissed status failure stays dismissed until status recovers", async ({ page }) => {
  await page.clock.install();
  await mockNative(page, { replies: { status: { fail: "Status unavailable" } } });
  await page.goto("/");
  await page.getByRole("button", { name: "Dismiss error" }).click();
  const reads = await statusReads(page);
  await page.clock.fastForward(60_001);
  await expect.poll(() => statusReads(page)).toBe(reads + 1);
  await expect(page.getByRole("alert")).toHaveCount(0);
  await setReply(page, "status", demoStatus);
  await page.clock.fastForward(60_001);
  await expect(page.getByText("Manual mode configured", { exact: true }).first()).toBeVisible();
  await setReply(page, "status", { fail: "Status unavailable" });
  await page.clock.fastForward(60_001);
  await expect(page.getByRole("alert")).toBeVisible();
});

test("status checks slow down while the window is hidden and resume when shown", async ({ page }) => {
  await page.clock.install();
  await mockNative(page);
  await page.goto("/");
  await expect(page.getByText("Manual mode configured", { exact: true }).first()).toBeVisible();
  const reads = await statusReads(page);
  const extra = async () => await statusReads(page) - reads;
  const setHidden = (hidden: boolean) => page.evaluate(hidden => {
    (window as any).appWindow.is_visible = !hidden;
    if (!hidden) window.dispatchEvent(new Event("focus"));
  }, hidden);
  await setHidden(true);
  await page.clock.runFor(4 * 60_000);
  expect(await extra()).toBe(0);
  await page.clock.runFor(60_000);
  await expect.poll(extra).toBe(1);
  await page.clock.runFor(2 * 60_000);
  await setHidden(false);
  await expect.poll(extra).toBe(2);
});

test("activity search matches package outcomes", async ({ page }) => {
  const aborted = { ...installed, state: "partialOrFailed", results: [{ ...installed.results[0], result: "Aborted" }] };
  await mockNative(page, { replies: { history: { entries: [], lastOperation: null, operations: [aborted] } } });
  await page.goto("/");
  await page.getByRole("button", { name: "History", exact: true }).click();
  await page.getByRole("textbox", { name: "Search history" }).fill("aborted");
  await expect(page.locator(".activity-entry")).toHaveCount(1);
});

test("a damaged driver exclusion is listed, blocks drivers and can be removed", async ({ page }) => {
  await mockNative(page, { replies: { driverRules: [{ id: installed.id, hardwareId: "", label: "Damaged exclusion record", createdAt: "", damaged: true }], removeDriverRule: [], scan: demoScan } });
  await page.goto("/");
  await expect(page.getByRole("checkbox", { name: "Select Windows security update" })).toBeVisible();
  await expect(page.getByRole("checkbox", { name: "Select Display driver" })).toHaveCount(0);
  await page.getByRole("button", { name: "Settings", exact: true }).click();
  await expect(page.getByText(/every driver stays blocked/)).toBeVisible();
  await page.getByRole("button", { name: "Remove damaged record", exact: true }).click();
  await expect(page.getByRole("status")).toContainText("Device exclusion removed");
});

test("release notes fall through to the matching source and say when they were shortened", async ({ page }) => {
  const general = "https://support.microsoft.com/general", kb = "https://support.microsoft.com/help/1234";
  const notes = { source: general, retrievedAt: new Date().toISOString(), title: "General", sections: [], unavailableReason: "This is a general support page." };
  await mockNative(page, { cached: { ...demoScan, updates: [{ ...security, kbIds: ["1234"], supportUrls: [general, kb] }] },
    replies: { [`notes ${general}`]: notes, [`notes ${kb}`]: { ...notes, source: kb, unavailableReason: null, truncated: true, sections: [{ heading: "Improvements", text: "Fixes startup." }] } } });
  await page.goto("/");
  await page.getByRole("button", { name: "Load official notes here" }).click();
  await expect(page.getByText("Improvements", { exact: true })).toBeVisible();
  await expect(page.getByText(/shortened/)).toBeVisible();
});

test("cached notes for packages no longer listed are removed after a check", async ({ page }) => {
  await mockNative(page, { replies: { scan: demoScan } });
  await page.goto("/");
  await page.evaluate(id => { localStorage.setItem(`update-controller.notes.${id}.1`, "{}"); localStorage.setItem("update-controller.notes.gone.1", "{}"); }, security.id);
  await check(page);
  await expect(page.getByRole("status")).toContainText("Found 3");
  const keys = await page.evaluate(() => Object.keys(localStorage));
  expect(keys).toContain(`update-controller.notes.${security.id}.1`);
  expect(keys).not.toContain("update-controller.notes.gone.1");
});
