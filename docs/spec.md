# TimeTwin: requirements specification

Status: Draft 4, 2026-12-17
Repository: `github.com/EvanBasalik/TimeTwin` (MIT license)

## 1. Purpose

TimeTwin is a system tray app. It finds a time with a time zone in pasted or typed text, and it adds the UTC time. The user pastes and types as usual. The app changes the text only in the apps on its allowlist.

Example, with US Eastern time:

| Input | Output |
|---|---|
| `2:30 PM ET` | `2:30 PM ET (19:30 UTC)` |
| `Tue 11pm ET` | `Tue 11pm ET (04:00 UTC +1)` |
| `Dec 18, 9:30 AM PT` | `Dec 18, 9:30 AM PT (17:30 UTC)` |

## 2. Scope

### 2.1 In scope for version 1

- Windows 11 and Windows 10 22H2, on x64 and Arm64.
- The default allowlist contains these primary target apps:

  | App | Process | Rich-text engine |
  |---|---|---|
  | Microsoft Word | `WINWORD.EXE` | Office (Word) |
  | New Microsoft Teams | `ms-teams.exe` | WebView2 (Chromium) |
  | Classic Outlook | `OUTLOOK.EXE` | Office (Word editor) |
  | New Outlook | `olk.exe` | WebView2 (Chromium) |
  | OneNote | `ONENOTE.EXE` | Office (OneNote) |
  | PowerPoint | `POWERPNT.EXE` | Office (PowerPoint) |
  | Slack | `slack.exe` | Electron (Chromium) |
  | Zoom Workplace | `Zoom.exe` | Zoom (Qt) |

- A cross-platform core library. The core has no Windows-specific code.

### 2.2 Later

- macOS and Linux versions. These need their own paste hook and app detection.
- Other apps on the allowlist, for example a browser.

### 2.3 Out of scope

- Calendar invitations and meeting-time fields.

## 3. Inline paste and typing

1. The app watches for `Ctrl+V` and `Shift+Insert` with a low-level keyboard hook.
2. If the foreground process is not on the allowlist, the keystroke passes through unchanged.
3. If the process is on the allowlist, the app blocks the keystroke and reads the clipboard.
4. The app finds each time in the text and adds the UTC time.
5. The app writes the changed text to the clipboard, then sends the paste keystroke again.
6. After the paste, the app restores the original clipboard content.

Rules:

- The hook callback must return in less than 50 ms. Do the parse on a worker thread, not in the hook.
- If the parse fails or takes more than 300 ms, paste the original text unchanged. Never block a paste.
- Mark the app's own clipboard writes with `ExcludeClipboardContentFromMonitorProcessing`. These writes then stay out of Windows clipboard history (`Win+V`).
- Mark the resent keystroke, so that the hook does not process it a second time.
- If the text already holds a UTC time for a match, do not change that match.
- Keep rich text. Update the `HTML Format`, `Rich Text Format`, and `CF_UNICODETEXT` clipboard formats together. Do not change other markup.
- Office apps prefer their own private clipboard formats over HTML. When the app changes a time, it removes the private Office formats from the clipboard. Thus Word and OneNote paste the changed HTML or RTF. Some Office-only formatting can be lost in this case.
- `Ctrl+Z` in the target app removes the full paste. The raw-paste hotkey (section 7) then pastes the original text.

### 3.1 Typed-time detection

The app also adds the UTC time when the user types a time and zone in an allowlisted app. The design is a hybrid of a keystroke buffer and a UI Automation (UIA) check.

1. The keyboard hook keeps a buffer of the last 40 typed characters for the foreground window.
2. A trigger key starts a check. The trigger keys are a space, comma, period, semicolon, closing bracket, `Tab`, and `Enter`.
3. If the buffer does not end with a time and zone, the key passes through unchanged. A quick check runs first. The full parse runs only when the quick check passes. A near-match that does not parse does not hold the key.
4. If the buffer has a possible match, the app reads the text before the cursor through the UIA `TextPattern`.
5. If the UIA text confirms the match, the app inserts the UTC text before the trigger key. Example: `2pm ET` then a space gives `2pm ET (19:00 UTC) `.
6. If UIA is not available, the app uses the buffer text, but only when the buffer is in sync (see the rules below).

Rules:

- The default behavior is automatic insert, with no prompt.
- Type the added text as Unicode keys. Send it in one `SendInput` call, together with the trigger key and any keys held during the check. The text then arrives in one step. This path does not change the clipboard, and it does not wait for the target app to paste. `Ctrl+Z` removes the text as the app undoes typed text.
- If the added text holds a control character, for example a line break, insert it through the clipboard, with the same clipboard rules as section 3. Some editors, for example Word and Teams, remove a space at the start of pasted text. Thus the app types the leading space as a key, then pastes the rest.
- After a clipboard insert, replay held text keys directly. A held shortcut or navigation key waits for the clipboard restore. The restore runs in the background, and the next insert waits until it is complete.
- For `Enter`, the app holds the key, inserts the text, and then sends `Enter`. In Teams and new Outlook, `Enter` can send the message. The UTC text must arrive first.
- If the check takes more than 150 ms, let the trigger key through and do not insert text.
- The buffer is out of sync after a mouse click, an arrow key, `Home`, `End`, `Page Up`, `Page Down`, or a focus change. Clear the buffer on each of these events.
- `Backspace` removes the last character from the buffer.
- If the text after the match already holds a UTC time, do not insert text.
- A pause in the tray menu stops typed-time detection and inline paste together.
- A setting turns typed-time detection off separately from inline paste.

### 3.2 Convert hotkey

The convert hotkey (section 7) converts the time and zone directly before the cursor. It works in any app, not only allowlisted apps. Use it when automatic detection does not trigger.

1. The app reads the text before the cursor through UIA.
2. If UIA is not available, the app sends `Ctrl+Shift+Left` up to six times to select the text, then copies the selection.
3. The app parses the text and inserts the UTC text after the match.
4. The app restores the cursor position and the original clipboard content.

## 4. Input formats

The parser accepts these forms. Text that does not match stays unchanged.

| Form | Examples |
|---|---|
| Time and zone | `2pm ET`, `2:30 PM EST`, `14:00 CET`, `9.30am PT` |
| Day name, time, and zone | `Tue 3pm PT`, `Tuesday 15:00 GMT` |
| Date, time, and zone | `Dec 18 9:30 AM ET`, `18 Dec 2026 14:00 CET`, `2026-12-18 14:00 ET` |
| Time range and zone | `2-3pm ET`, `14:00–15:30 CET` |
| UTC offset | `14:00 UTC-5`, `2pm GMT+1` |
| Time and zone name | `2 pm Eastern`, `2pm eastern time`, `9am Pacific Standard Time`, `14:00 Central European Time` |

Rules:

- A time without a zone stays unchanged. The app does not guess the zone.
- A numeric date such as `12/11` uses the date order from the OS locale. A setting can override this order.
- For a time range, convert both ends: `2-3pm ET (19:00-20:00 UTC)`.
- A UTC offset can be from -14:00 to +14:00, with minutes from 00 to 59. Text with a different offset, for example `UTC+14:30` or `GMT+5:60`, stays unchanged.
- Only ASCII digits and the ASCII colon are in scope. Full-width digits, Arabic-Indic digits, and a full-width colon stay unchanged.
- The app does not add a second UTC time. The check for an existing UTC time ignores case, so `19:00 utc` counts.

## 5. Date inference

| Input | Date that the app uses |
|---|---|
| Time only | Today, in the source time zone |
| Day name | The next date with that day name. If today has that day name and the time is still ahead, use today. |
| Full date | That date |

- Inline paste never moves a date into the past. Use the custom paste dialog (section 6) for a past date.
- The app uses the date to apply the correct daylight saving time (DST) rule.
- During the repeated hour at the end of DST, use the first instance. The custom paste dialog lets the user pick the other instance.
- If the time does not exist because of the DST change, paste the text unchanged.

## 6. Day offset

When the UTC time falls on a different calendar day from the source time, add a day offset:

- One day later: `+1`. Example: `Tue 11pm ET (04:00 UTC +1)`.
- One day earlier: `-1`. Example: `Wed 1am CET (00:00 UTC -1)`.
- Same day: no offset.

This rule applies to every input form in section 4.

## 7. Hotkeys

All hotkeys are configurable. If a hotkey is already in use, the app shows a warning in settings.

| Action | Default |
|---|---|
| Inline paste (allowlisted apps only) | `Ctrl+V`, `Shift+Insert` |
| Custom paste dialog | `Ctrl+Alt+Shift+V` |
| Raw paste (no change) | `Ctrl+Alt+Shift+R` |
| Convert the time before the cursor (section 3.2) | `Ctrl+Alt+Shift+T` |
| Pause or resume | Tray menu only. No default hotkey. |

Do not use `Ctrl+Alt+V` as a default. Office uses it for Paste Special.

## 8. Custom paste dialog

The custom paste hotkey opens a small dialog near the cursor. The dialog works in any app, not only allowlisted apps.

The dialog contains:

1. The source text from the clipboard, with the detected time selected.
2. A date picker. Past dates are permitted.
3. A time field and a source time-zone picker.
4. A list of target time zones, with a check box for each zone. UTC is always on.
5. A format picker for this paste, from the output templates in section 9.
6. A live preview of the final text.
7. An **Insert** button. `Enter` inserts and `Esc` cancels.

Rules:

- The user can save the current target zones as the default for the dialog.
- If the clipboard holds no time, the dialog opens with the current date and time in the home time zone.
- After **Insert** or **Cancel**, focus returns to the previous window.

Example: `Thu 4pm ET (21:00 UTC · 22:00 CET · 02:30 IST +1)`.

## 9. Output templates

A template sets the format of the added text. The user selects one template as the default.

| Name | Template | Result |
|---|---|---|
| Brackets (default) | `{original} ({utc} UTC{offset})` | `2:30 PM ET (19:30 UTC)` |
| Zulu | `{original} ({utc}Z{offset})` | `2:30 PM ET (19:30Z)` |
| ISO 8601 | `{original} ({utcIso})` | `2:30 PM ET (2026-12-17T19:30Z)` |
| Slash | `{original} / {utc} UTC{offset}` | `2:30 PM ET / 19:30 UTC` |

- The UTC time always uses the 24-hour format.
- The user can add a custom template in the settings file. A custom template must start with `{original}` and can use only the placeholders `{utc}`, `{utcIso}`, `{offset}`, and `{others}`. If a template is not valid, the app uses the Brackets template.

## 10. Time zones

- Store all zones as IANA IDs, for example `America/New_York`.
- The home zone comes from the OS by default. The user can change it.
- Abbreviations map to IANA IDs through a configurable table. Default entries: ET, EST, EDT, CT, CST, CDT, MT, MST, MDT, PT, PST, PDT, GMT, BST, CET, CEST, IST.
- Some abbreviations have more than one meaning. CST can mean US Central or China Standard Time. IST can mean India or Irish Standard Time. The table sets one meaning for each abbreviation.
- Zone names are also accepted: Eastern, Central, Mountain, and Pacific, each alone or with `Time`, `Standard Time`, or `Daylight Time`. Also Greenwich Mean Time, British Summer Time, Central European Time, Central European Summer Time, and India Standard Time. Names ignore case. A name acts the same as its abbreviation, for example `Eastern` as `ET`.
- If the user writes `EST` in summer, treat it as `America/New_York` and apply DST. A setting can make the app use a fixed offset instead.
- Support zones with 30-minute and 45-minute offsets, for example India (+5:30) and Nepal (+5:45).

## 11. System tray

The tray icon menu contains:

- Pause or Resume
- Custom paste
- Settings
- Start with Windows (check box)
- Check for updates (only when this setting is on)
- About
- Exit

The tray icon has three states: active, paused, and error.

## 12. Autostart

- The installer turns on autostart by default.
- Use the per-user `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` registry key. No admin rights are necessary.
- The tray menu and the settings window control the same value.

## 13. Settings

- Store settings in `%APPDATA%\TimeTwin\settings.json`.
- The settings window has Export and Import buttons, to move settings to a different device.
- Settings include the home zone, the allowlist, hotkeys, the default template, the dialog's target zones, the abbreviation table, and the update check.
- If the file is not valid, the app uses the defaults, keeps a backup of the bad file, and shows a tray notification. A file with a duplicate property name is not valid.
- To open the settings window, use the tray menu, or start TimeTwin again. A second start does not start a second copy. It opens the settings window of the running copy.
- **Hotkey editor:** Each hotkey shows its keys as key caps, with an edit (pencil) button. The edit button opens a dialog. The user pushes the new key combination, and the dialog shows it as key caps. The dialog accepts the Win key. Save keeps the new combination, Reset sets the default, and Cancel closes the dialog without a change. Enter, Esc, and Tab without a modifier operate the dialog and do not record.
- **Allowlist editor:** The allowlist shows one process name in each row. The user can select a row and remove it, or type a name and add it. "Select running apps…" opens a list of the processes that run in the user session now. The user selects one or more processes and selects Add. The app adds their executable names and removes them from the list. The list stays open, so the user can add more apps. Done closes the list.
- An empty allowlist entry does not match a process.

## 14. Accessibility

Target: Web Content Accessibility Guidelines (WCAG) 2.2, level AA, for all windows and dialogs.

- **Keyboard:** All controls work without a mouse. The tab order follows the visual order. Focus is always visible.
- **Screen readers:** Every control has an accessible name and role through Windows UI Automation. Test with Narrator and NVDA.
- **Status updates:** The preview in the custom paste dialog, the hotkey warning, and the "Added" text in the app picker use live regions. Screen readers read each change.
- **Contrast:** Text and controls meet a 4.5:1 contrast ratio. The app obeys Windows contrast themes. In a contrast theme, secondary text is not dimmed, and the key caps use the theme highlight colors. Error text uses the theme error color. The key-cap text is black or white, whichever has the higher contrast with the accent color.
- **Timing:** A notification closes after 6 seconds. It stays open while the pointer is on it or a control in it has focus.
- **Text size:** The app obeys the Windows text-size setting up to 225%, with no cut text.
- **Color:** Color is never the only signal. The tray-icon states also differ in shape.
- **Motion:** No animation. If animation is added later, obey the Windows setting that turns animation off.
- **Feedback:** An optional sound or notification can confirm each change. Both are off by default. The sound is a short, quiet two-note tick, not the Windows default beep.
- **Hotkeys:** The user can change every hotkey, including a change to a hotkey that uses one hand.

## 15. Logo and icons

- Keep the logo source as an SVG file in the repository.
- Export a multi-size ICO file: 16, 20, 24, 32, 40, 48, 64, and 256 pixels.
- Make tray-icon variants for the light theme, the dark theme, and high-contrast themes.
- The light and dark tray icons use the color logo. The dark variant uses a lighter blue for the back clock.
- The high-contrast tray icons use a single-color glyph with a black halo.
- Make tray-icon variants for the active, paused, and error states. A badge on the logo shows the paused and error states.
- The icon must be clear at 16 pixels and at 200% display scaling.
- The installer shows a splash image (`assets/installer/splash.png`) and adds one Start menu shortcut. It adds no desktop shortcut.

## 16. Privacy and security

- The app makes no network calls, with one exception: the optional update check.
- The app does not log, store, or send clipboard content.
- The typed-text buffer stays in memory only. It holds at most 40 characters and clears on each focus change. The app never writes it to disk or to a log.
- The keyboard hook reads keys only for the typed-time check. Some security tools flag keyboard hooks. The README must explain the hook, and a signed build lowers this risk.
- No telemetry.
- Diagnostic logs are off by default. When on, the logs contain events and errors only, with no clipboard text.

## 17. Architecture

| Project | Content |
|---|---|
| `TimeTwin.Core` | Parser, time-zone conversion, templates, settings model. No OS-specific code. |
| `TimeTwin.Platform.Windows` | Keyboard hook, clipboard access, foreground-process check, autostart. |
| `TimeTwin.App` | Avalonia UI: tray icon, custom paste dialog, settings window. |
| `TimeTwin.Core.Tests` | xUnit tests for the core. |
| `TimeTwin.Platform.Windows.Tests` | Tests for the clipboard HTML update and the hook logic. |

- Target .NET 10 (long-term support).
- Use `TimeZoneInfo` with IANA IDs.
- Use Avalonia UI for all windows and the tray icon, so the UI can move to macOS and Linux later.
- Put each OS-specific service behind an interface in `TimeTwin.Core`.

## 18. Tests

The core tests must cover:

- DST start and end for `America/New_York` and `Europe/Berlin`, including the repeated hour and the missing hour.
- A UTC day offset of +1 and -1.
- A leap day (`2028-02-29`).
- A southern-hemisphere zone, for example `Australia/Sydney`.
- Offsets of +5:30 and +5:45.
- Each input form in section 4.
- Text that already holds a UTC time.
- Text with no time, which must stay unchanged.
- Typed-time detection: each trigger key, `Backspace`, each buffer-clear event, and the `Enter` hold-and-send order.
- An HTML clipboard fragment with formatting around the time.

### 18.1 Tests for the primary target apps

The CI runners do not have Office or Teams. Thus the tests use three levels. Only level 3 needs the real apps.

| Level | What it tests | Needs the real app | Runs in CI |
|---|---|---|---|
| 1. Fixture tests | Clipboard content captured one time from each app (HTML, RTF, and text), stored in `tests/fixtures/<app>/`. The tests change each fixture and compare the result with an expected file. | No | Yes |
| 2. Stub-app tests | A small test app with a rich-text box and a WebView2 control. The test copies the stub to a temporary folder with each target process name, for example `WINWORD.EXE`. The test then sends `Ctrl+V` and reads the pasted content. | No | Yes, on a Windows runner with a desktop session |
| 3. Smoke tests | A manual checklist: paste each fixture into each real app, then make sure the result is correct. | Yes | No. Do before each release. |

- Each primary target app must have at least one level 1 fixture for each input form in section 4.
- Add a tool, `tools/CaptureClipboard`, that saves all clipboard formats to a fixture folder. Use it to make new fixtures when an app changes its clipboard output.
- Level 1 and level 2 cover the allowlist check, the format update, and the private Office format removal. They do not prove how the real app renders the paste.

## 19. Repository and build

- Host the code on GitHub at `EvanBasalik/TimeTwin`, with the MIT license.
- Start the README with this tagline, word for word:

  > Typing "2:30 PM ET," then going back to work out UTC for everyone else, was a time waster. Now every time you type gets a twin. (The evil one is in UTC.)
- Use GitHub Actions to build and test on each push and pull request.
- Build self-contained single-file binaries for `win-x64` and `win-arm64`.
- Use Velopack for a per-user installer, updates from GitHub Releases, and a signing step.
- Publish each release on GitHub Releases. Add a winget package later.

## 20. Code signing

- Prepare the release workflow for Azure Artifact Signing.
- A repository variable, `SIGNING_ENABLED`, controls the signing step. The default is `false`.
- When `SIGNING_ENABLED` is `false`, the workflow publishes unsigned binaries.
- Use OpenID Connect (OIDC) federation from GitHub Actions to Azure. Store no secrets in the repository.
- Keep the Azure account name, certificate profile name, and endpoint in repository variables.
- Document in the README that unsigned builds cause a Microsoft Defender SmartScreen warning.

## 21. Updates

- The update check is opt-in and is off by default.
- When on, the app checks GitHub Releases one time each day.
- The app shows a tray notification for a new version. The app never installs an update without user approval.

## 22. Decisions

| Question | Decision |
|---|---|
| App name | TimeTwin |
| GitHub owner | `EvanBasalik` (personal account) |
| License | MIT |
| Logo | Generate a first draft. The owner then edits it. |
| Primary target apps | Word, Teams, classic Outlook, new Outlook, and OneNote, with tests for each app (section 18.1) |
