# TimeTwin

> Typing "2:30 PM ET," then going back to work out UTC for everyone else, was a time waster. Now every time you type gets a twin. (The evil one is in UTC.)

TimeTwin is a Windows system tray app. When you type or paste a time with a time zone in Teams, Outlook, Word, or OneNote, TimeTwin adds the UTC time.

| You type | TimeTwin writes |
|---|---|
| `2:30 PM ET` | `2:30 PM ET (19:30 UTC)` |
| `Tue 11pm ET` | `Tue 11pm ET (04:00 UTC +1)` |
| `2-3pm ET` | `2-3pm ET (19:00-20:00 UTC)` |

The requirements are in [docs/spec.md](docs/spec.md).

## Install

1. Open the [latest release](https://github.com/EvanBasalik/TimeTwin/releases/latest).
2. Download `TimeTwin-win-x64-Setup.exe`. On an Arm64 device, download `TimeTwin-win-arm64-Setup.exe`.
3. Run the setup file. The installer is per-user and needs no admin rights.

TimeTwin starts with Windows by default. To change this, use **Start with Windows** in the tray menu.

TimeTwin runs on Windows 11 and Windows 10 22H2, on x64 and Arm64.

### SmartScreen warning

Unsigned builds cause a Microsoft Defender SmartScreen warning. To run an unsigned build, select **More info**, then **Run anyway**. A signed build does not show this warning. The release workflow signs a build only when signing is set up (see [Release](#release)).

## How it works

| Feature | What it does | Where |
|---|---|---|
| Inline paste | `Ctrl+V` or `Shift+Insert` pastes the text with the UTC time added. | Allowlisted apps |
| Typed-time detection | After you type a time and zone, a space, comma, period, semicolon, closing bracket, `Tab`, or `Enter` adds the UTC time. | Allowlisted apps |
| Convert hotkey | Adds the UTC time after the time and zone before the cursor. | All apps |
| Custom paste dialog | Lets you set the date, the time, the zones, and the format, then inserts the text. | All apps |
| Raw paste | Pastes the clipboard with no change. | All apps |

The default allowlist is `WINWORD.EXE`, `ms-teams.exe`, `OUTLOOK.EXE`, `olk.exe`, `ONENOTE.EXE`, `POWERPNT.EXE`, `slack.exe`, and `Zoom.exe`.

Inline paste keeps rich text. One `Ctrl+Z` in the target app removes the paste or the added text. After the paste, TimeTwin puts your original clipboard content back.

### Hotkeys

You can change all hotkeys in the settings window.

| Action | Default |
|---|---|
| Custom paste dialog | `Ctrl+Alt+Shift+V` |
| Raw paste (no change) | `Ctrl+Alt+Shift+R` |
| Convert the time before the cursor | `Ctrl+Alt+Shift+T` |
| Pause or resume | Tray menu only |

### Time zones

TimeTwin knows these abbreviations by default: ET, EST, EDT, CT, CST, CDT, MT, MST, MDT, PT, PST, PDT, GMT, BST, CET, CEST, and IST. Each abbreviation has one meaning. For example, CST means US Central, and IST means India. You can change the table in the settings file.

A time with no zone stays unchanged. TimeTwin does not guess the zone.

## The keyboard hook

TimeTwin uses a low-level keyboard hook. The hook is necessary for two features:

- Inline paste. The hook catches `Ctrl+V` and `Shift+Insert` in allowlisted apps.
- Typed-time detection. The hook keeps the last 40 typed characters in memory, to find a time and zone.

Some security tools flag a keyboard hook. A signed build lowers this risk. The hook only reads keys for these two features. To stop the hook features, select **Pause** in the tray menu.

## Privacy

- TimeTwin makes no network calls. The only exception is the optional update check, which is off by default.
- TimeTwin does not log, store, or send clipboard content.
- The typed-text buffer stays in memory only. It holds at most 40 characters and clears on each focus change.
- TimeTwin has no telemetry.
- Diagnostic logs are off by default. When on, the logs contain events and errors only, with no clipboard text or typed text. The logs are in `%LOCALAPPDATA%\TimeTwin\logs`. TimeTwin keeps them for 7 days.

## Settings

The settings window holds the most frequent settings. All settings are in `%APPDATA%\TimeTwin\settings.json`. Use **Export** and **Import** in the settings window to move your settings to a different device.

If the settings file is not valid, TimeTwin uses the defaults, keeps a backup of the bad file, and shows a notification. If the file has only some of the values, TimeTwin uses the defaults for the missing values.

To add a custom output template, add an entry to `customTemplates` in the settings file. A template must start with `{original}`:

```json
{
  "customTemplates": [
    { "name": "Short", "pattern": "{original} [{utc}Z{offset}]" }
  ]
}
```

To change an abbreviation, add an entry to `abbreviations`:

```json
{
  "abbreviations": [
    { "abbreviation": "IST", "ianaId": "Europe/Dublin" }
  ]
}
```

## Build from source

You need the .NET 10 SDK.

```powershell
dotnet build TimeTwin.sln -c Release
dotnet test TimeTwin.sln -c Release
```

The app is at `src\TimeTwin.App\bin\Release\net10.0-windows\TimeTwin.exe`.

| Project | Content |
|---|---|
| `TimeTwin.Core` | Parser, time-zone conversion, templates, and the settings model. No OS-specific code. |
| `TimeTwin.Platform.Windows` | Keyboard hook, clipboard access, foreground-process check, and autostart. |
| `TimeTwin.App` | Avalonia UI: tray icon, custom paste dialog, and settings window. |

### Tests

The tests have three levels (spec section 18.1):

1. Unit tests in `tests/TimeTwin.Core.Tests` check the parser, the conversion, and the templates.
2. Fixture tests in `tests/TimeTwin.Platform.Windows.Tests` check the clipboard change for each app and each input form. The fixtures are in `tests/fixtures/<app>/<form>`. Each folder has the clipboard formats and an `expected.txt` file. Line 1 is the expected text. Line 2 is the inserted text.
3. Desktop tests start `tests/TimeTwin.StubApp` with the process name of a target app. They send Ctrl+V through the real keyboard hook and read the pasted content.

The desktop tests take the keyboard focus and use the clipboard. They run only when `TIMETWIN_DESKTOP_TESTS` is `1`:

```powershell
$env:TIMETWIN_DESKTOP_TESTS = '1'
dotnet test tests\TimeTwin.Platform.Windows.Tests -c Release --filter Category=Desktop
```

Do not use the keyboard or the mouse while these tests run.

To make the fixtures again, run this command from the repository root:

```powershell
dotnet run --project tools\CaptureClipboard -c Release -- synth tests\fixtures
```

### Icons

The logo source is `assets/logo.svg`. The tray icon sources are in `assets/tray`. To make the ICO and PNG files again after you change an SVG file, run this command from the repository root:

```powershell
dotnet run --project tools/IconGen -- .
```

The tool writes the files to `src/TimeTwin.App/Assets` and `assets/logo-256.png`.

## Release

1. Do the manual checks in [docs/smoke-test.md](docs/smoke-test.md).
2. Push a tag, for example `git tag v0.1.0` and then `git push origin v0.1.0`.

The release workflow builds, tests, and packs `win-x64` and `win-arm64` with Velopack. Then it publishes a GitHub release.

Signing with Azure Artifact Signing is off by default. To turn it on, set these repository variables:

| Variable | Value |
|---|---|
| `SIGNING_ENABLED` | `true` |
| `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` | The app registration that has an OpenID Connect (OIDC) federated credential for this repository |
| `AZURE_SIGNING_ENDPOINT` | The Artifact Signing account endpoint |
| `AZURE_SIGNING_ACCOUNT` | The Artifact Signing account name |
| `AZURE_SIGNING_PROFILE` | The certificate profile name |

The identity needs the *Artifact Signing Certificate Profile Signer* role. The workflow uses OIDC, so the repository holds no secrets.

The update check in the app reads GitHub Releases with no token. Thus the update check works only when the repository is public.

## License

MIT. See [LICENSE](LICENSE).
