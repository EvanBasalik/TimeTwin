# Manual smoke test

Do these checks before each release. Use an installed build from the release workflow, not a local build.

Record the build version, the Windows version, and the architecture (x64 or Arm64) with the results.

## Preparation

1. Install TimeTwin with the setup file.
2. Make sure that the tray icon shows the active state.
3. Copy this text to the clipboard: `Sync is Thu 2:30 PM ET, see you.`

## Inline paste

Do these steps in each app: Word, new Teams, classic Outlook, new Outlook, and OneNote.

1. Paste with `Ctrl+V`.
2. Make sure that the text is `Sync is Thu 2:30 PM ET (19:30 UTC), see you.` In summer, the UTC time is `18:30`.
3. Paste one more time with `Shift+Insert`. Make sure that the result is the same.
4. Push `Ctrl+Z`. Make sure that the full paste goes away.
5. Paste with `Ctrl+Alt+Shift+R`. Make sure that the text has no UTC time.
6. Paste into Notepad with `Ctrl+V`. Make sure that the text has no UTC time, because Notepad is not on the allowlist.
7. Copy bold text that holds a time, then paste it. Make sure that the bold format stays.
8. Open the clipboard history with `Win+V`. Make sure that the changed text is not in the history.

## Typed-time detection

Do these steps in each app on the allowlist.

1. Type `Standup 10:15 CET` and then a space. Make sure that the text is `Standup 10:15 CET (09:15 UTC) `.
2. Type `and 3pm PST.` Make sure that the text is `and 3pm PST (23:00 UTC).`
3. In Teams, type `call at 2pm ET` and then push `Enter`. Make sure that the sent message holds the UTC time.
4. Type `2pm ET`, click in a different place in the text, and then type a space. Make sure that the app adds no text.
5. Type `10:00 UTC` and then a space. Make sure that the app adds no text.

## Convert hotkey

1. In Notepad, type `Ping at 4pm EST`.
2. Push `Ctrl+Alt+Shift+T`.
3. Make sure that the text is `Ping at 4pm EST (21:00 UTC)`.
4. Type `Ping at 4pm` with no zone, then push `Ctrl+Alt+Shift+T`. Make sure that the app beeps and adds no text.

## Custom paste dialog

1. Copy `Thu 4pm ET`, then push `Ctrl+Alt+Shift+V` in Notepad.
2. Make sure that the dialog opens fully on the screen, near the cursor.
3. Select CET and IST as target zones. Make sure that the preview changes.
4. Push `Enter`. Make sure that the text goes into Notepad and that the focus goes back to Notepad.
5. Open the dialog again, then push `Esc`. Make sure that no text goes into Notepad.
6. Do steps 1–4 with the keyboard only. Make sure that the focus is always visible.

## Tray menu and settings

1. Select **Pause**. Make sure that the tray icon changes shape, and that inline paste and typed-time detection stop.
2. Select **Resume**.
3. Turn **Start with Windows** off and on. Make sure that the settings window shows the same value.
4. Open **Settings**, change the default template to **Zulu**, and save. Make sure that a paste gives `(19:30Z)`.
5. Export the settings, change a value, then import the file. Make sure that the value comes back.
6. Write `{` to `%APPDATA%\TimeTwin\settings.json`, then start TimeTwin. Make sure that a notification shows, and that a backup of the bad file exists.
7. While TimeTwin runs, start `TimeTwin.exe` again. Make sure that the settings window opens, and that only one TimeTwin process runs.
8. In **Settings**, select the pencil button next to **Convert**. Push `Win+Shift+U`. Make sure that the dialog shows the key caps `Win`, `Shift`, and `U`. Select **Save**, then **Save** in the settings window. Make sure that `Win+Shift+U` converts a time.
9. Open the hotkey dialog again and select **Reset**. Make sure that the dialog shows the default hotkey.
10. Select **Select running apps…**. Select Notepad, then select **Add**. Make sure that the list stays open and Notepad goes off the list. Select **Done**. Make sure that `Notepad.exe` shows in the allowlist. Select it and select **Remove**.

## Accessibility

1. Start Narrator. Make sure that Narrator reads the name of each control in the settings window and the custom paste dialog.
2. Make sure that Narrator reads each change to the preview in the custom paste dialog.
3. Set the Windows text size to 225%. Make sure that no text is cut in the windows.
4. Turn on a contrast theme. Make sure that the windows and the tray icon are clear.

## Uninstall

1. Uninstall TimeTwin from **Settings** > **Apps**.
2. Make sure that the tray icon goes away and that the `Run` registry value for TimeTwin is gone.
