import { expect, it } from "vitest";
import { demoScan } from "./demo";
import { daysAgo, discovered, identity, ruleExcludes, scanAge, sortUpdates } from "./updateList";
it("identifies new identities and changed revisions rather than titles", () => {
  const original = demoScan.updates[0];
  const revised = { ...original, revision: original.revision + 1 };
  expect([...discovered([original, revised], [original])]).toEqual([identity(revised)]);
});
it("sorts packages without mutating scan order and reports cached age", () => {
  expect(sortUpdates(demoScan.updates, "size")[0].title).toBe(".NET reliability update");
  expect(sortUpdates(demoScan.updates, "newest").at(-1)?.title).toBe("Display driver");
  expect(demoScan.updates[0].title).toBe("Windows security update");
  expect(scanAge("2026-10-01T12:00:00Z", Date.parse("2026-10-04T12:00:00Z"))).toBe("3 days ago");
  expect(scanAge("invalid", Date.now())).toBe("check time unavailable");
});
it("uses singular and plural ages", () => {
  const now = Date.parse("2026-10-04T12:00:00Z");
  expect(scanAge("2026-10-04T11:00:00Z", now)).toBe("1 hour ago");
  expect(scanAge("2026-10-04T10:00:00Z", now)).toBe("2 hours ago");
  expect(scanAge("2026-10-03T12:00:00Z", now)).toBe("1 day ago");
  expect([0, 1, 2].map(daysAgo)).toEqual(["today", "1 day ago", "2 days ago"]);
});
it("blocks drivers by exact identity, unknown identity or a damaged rule", () => {
  const driver = demoScan.updates[2], rule = { id: "1", hardwareId: "pci\\ven_1234&dev_5678", label: "", createdAt: "" };
  expect(ruleExcludes(driver, [])).toBe(false);
  expect(ruleExcludes(driver, [rule])).toBe(true);
  expect(ruleExcludes(driver, [{ ...rule, hardwareId: "PCI\\OTHER" }])).toBe(false);
  expect(ruleExcludes(driver, [{ ...rule, hardwareId: "", damaged: true }])).toBe(true);
  expect(ruleExcludes({ ...driver, driver: null }, [rule])).toBe(true);
});
