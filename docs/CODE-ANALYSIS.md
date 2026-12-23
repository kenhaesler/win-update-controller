# Code analysis: bugs and suggested improvements

23 December 2026 · version 0.1.4 · commit `8945895`

Scope: all source in `src/`, `src-tauri/src/` and `native/UpdateController.Helper/`, plus the installer hooks and scripts. No source was changed, and no update was installed or policy modified.

## Status in 0.1.5

This report describes 0.1.4, and its line numbers refer to that version. In 0.1.5:

- **Fixed:** all 18 bugs, plus suggested improvements 1 to 7.
- **Still open:** improvement 8, the disposable VM tests. Real installs, policy changes and the installer lifecycle remain unexercised.
- **Limits of the fixes:** a cancelled administrator prompt was not triggered on a localized system, and window placement was tested by calculation, not on several real monitors.

## Baseline

| Check | Result |
|---|---|
| TypeScript type check | Passes |
| Frontend unit tests | 27 passed |
| Browser tests | 27 passed |
| Native assertions | 91 passed |
| Rust tests | None exist |
| `npm audit` | 4 vulnerabilities: 1 critical, 1 high, 2 moderate |

None of the bugs below is caught by the current tests.

How each finding was established:

- **Reproduced**: triggered by running the real source against a fake policy store or a mocked backend.
- **Live data**: seen in read-only Windows Update queries on a Windows 11 PC.
- **Code reading**: follows from the code, but was not triggered.

## Fix first

### 1. Manual mode can get permanently stuck

`native/UpdateController.Helper/PolicyTransaction.cs:17-19, 35` · Reproduced

**Cause.** Either of these leaves a saved backup that no longer matches the registry:

- Something outside the app removes or changes `NoAutoUpdate` after manual mode was enabled.
- Enabling is interrupted after the backup is saved but before the policy is written.

**Effect.** Enable and Restore both refuse from then on:

- Enable: "The previous policy transaction needs restoration or conflict resolution before enabling again."
- Restore: "The policy changed outside this app. It has been preserved; automatic restoration is unavailable."

`WindowsUpdates.Status()` also reports a conflict, which disables the Enable button. The only way out is editing the registry. During an interactive uninstall, choosing to restore the policy fails and aborts the uninstall; choosing to keep it still works.

**Suggested fix.**

- If the state is `prepared` and the current value equals the saved original, treat the transaction as never applied.
- For real outside changes, add an explicit, confirmed action to discard the old backup or re-apply manual mode.

## Medium

### 2. Reminders saved during an install are lost

`src/App.tsx:516-518` · Reproduced

`executeReview` filters the `reminders` list captured when the install began, then writes it back when the install ends. A reminder saved in between is deleted, even if it belongs to an unrelated package.

**Suggested fix.** Filter the current list, using a functional state update or a ref, and save that result.

### 3. A successful install can be reported as unconfirmed

`src/App.tsx:532-534` · Reproduced

After the operation succeeds, the app awaits a status read and a history read before showing the result. If either fails, the user sees "The update operation could not be confirmed", and the success and restart-required messages never appear. The Defender automation path has the same pattern (`src/App.tsx:422-428`), although it sets its notice first.

**Suggested fix.** Show the result immediately, then refresh status and history as a separate, non-fatal step.

### 4. A cancelled administrator prompt is misread on non-English Windows

`native/UpdateController.Helper/Program.cs:59`, `src/errors.ts:4` · Error code confirmed; not run on a localized system

The UI looks for `0x800704C7` or English text. The helper sends `Exception.HResult`, which is `0x80004005` for a cancelled prompt; the real code, 1223, is only in `Win32Exception.NativeErrorCode`. Recognition therefore depends on the English message. In other languages, cancelling an install would be shown as an operation that may have partly completed.

**Suggested fix.** Detect `Win32Exception` with `NativeErrorCode == 1223` in the helper and send a stable code.

### 5. Some packages show no official notes link

`native/UpdateController.Helper/WindowsUpdates.cs:37-41` · Live data

Windows returns only `http://` links for some packages, such as KB890830 and many drivers. The UI accepts only HTTPS. The `support.microsoft.com/help/<KB>` fallback is added only when Windows returns no links at all, so KB890830 has no usable link although its KB page loads and parses correctly.

`fetchNotes` also tries only the first accepted link, which can be a general page that does not match the KB.

**Suggested fix.** Always add the KB link when a numeric KB ID exists, and put it first.

## Smaller bugs

| # | Issue | Where | Evidence |
|---|---|---|---|
| 6 | Windows history times are already UTC but are converted from local time again. In Central Europe, exported times are 1–2 hours early and installs shortly after midnight show the previous day. | `WindowsUpdates.cs:262` | Live data, compared with the event log |
| 7 | `MaxDownloadSize` is shown as the download size. Windows 11 26H2 appears as 101.6 GB and Defender intelligence as 1.6 GB. Label it "up to". | `App.tsx:857, 948, 1536` | Live data |
| 8 | The "Cached results" label remains after a fresh scan triggered by a driver exclusion or "Check unresolved packages". | `App.tsx:173, 180` | Reproduced for exclusions |
| 9 | The "Found N available updates" message counts excluded packages that the list does not show. | `App.tsx:407` | Reproduced |
| 10 | Every package is marked "New" on the first check, when there is no previous check to compare with. | `App.tsx:404` | Reproduced |
| 11 | Activity search ignores package outcomes such as "Aborted", although the field offers searching by outcome. | `ActivityLog.tsx:10` | Reproduced |
| 12 | Known issues listed under their own `h3` headings are dropped. The live KB pages tried are not affected. | `ReleaseNotes.cs:61-66` | Reproduced with a synthetic page |
| 13 | Long release notes are cut at about 12,000 characters per section and 8 sections, with no notice to the user. | `ReleaseNotes.cs:70, 74` | Code reading |
| 14 | A policy change rejected before anything was written is logged as "uncertain". | `WindowsUpdates.cs:288` | Code reading |
| 15 | While status reads keep failing, a dismissed error returns every minute. | `App.tsx:302-306` | Code reading |
| 16 | A window snapped to the left edge of a second monitor can reopen on the first, because invisible borders place its origin on the neighbouring monitor. | `window_state.rs:19-22` | Code reading |
| 17 | One damaged driver-exclusion record makes every scan fail, and the UI cannot list or remove it. | `DriverRules.cs:19-21` | Code reading |
| 18 | "1 hours ago" and "1 days ago". | `updateList.ts:20`, `KnownIssueReview.tsx:33` | First one seen; second from code reading |

## Suggested improvements

1. **Update Vite** from 8.3.0 to 8.4.5, the version `npm audit` proposes. The Vite advisories concern the development server, which listens only on 127.0.0.1, so the risk to the shipped app is low.
2. **Add CI.** The repository has no workflow. Run the type check, unit, browser and native tests, plus a Rust build, on each push.
3. **Allow only one running instance.** If the app is hidden in the tray during an install, opening it again starts a second copy that shares the same saved data. A machine-wide lock already prevents two simultaneous servicing operations.
4. **Limit the activity log.** Records in `HKLM\SOFTWARE\UpdateController\Operations` are never removed, and opening History queries Windows again for each package in every running or uncertain operation.
5. **Make status checks cheaper.** Each check starts a new self-contained .NET process every 60 seconds, even when the window is hidden. Poll less often, or pause while hidden.
6. **Clean up cached release notes.** One entry is kept per package revision and never removed, so the cache can eventually fill WebView storage and block saving of preferences and reminders.
7. **Add Rust tests** for window placement and URL validation.
8. **Run the disposable VM tests.** Real installs, policy changes and installer upgrade/uninstall remain untested, as recorded in [VALIDATION.md](VALIDATION.md).

## Checked and ruled out

- **Optional updates missing from scans.** Microsoft's documentation suggests the default search might omit them. On the test PC, the default search returned the same 7 packages as a search across all deployment actions, including the 2 optional ones.

## Suggested order

1. Bugs 1–3: small changes, and each can start from a failing test.
2. Bugs 4 and 5.
3. The Vite update and CI.
4. The smaller bugs, starting with 6 and 7 because they show users wrong information.
