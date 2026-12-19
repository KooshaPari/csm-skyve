# Native WinUI 3 port, 2026-12-19

## Decisions

- Replace WPF with Microsoft.WindowsAppSDK 1.6.250602001, unpackaged and self-contained, targeting net8.0-windows10.0.19041.0 / win-x64.
- Keep the existing Any CPU solution configuration. The app's explicit x64 PlatformTarget and RuntimeIdentifier build correctly alongside Core, CLI, and Tests. No solution mapping change is necessary.
- Keep existing Windows CI build/test commands. They already build and test the complete solution on Windows.
- Use only built-in WinUI controls: NavigationView, AutoSuggestBox, ListView, ComboBox, InfoBar, Expander, ContentDialog, native file pickers, Mica and a custom title bar. No WPF or extra toolkit dependencies.
- Retain Core-backed scan, staging, backup/apply, compatibility, playset CRUD/import/export/diff, log analysis and safe save clone operations. All live configuration mutations remain behind explicit confirmation dialogs.
- Correct dirty-state tracking when a checkbox returns to its original value and open the selected local mod's folder rather than the parent Mods directory.
- Add persistent startup/unhandled exception diagnostics under %LOCALAPPDATA%\CsmSkyve\startup.log and an opt-in, non-destructive --verify-ui smoke check.

## Verified on native Windows

- Release solution build: 0 warnings, 0 errors.
- Solution tests: 45 passed, 0 failed, 0 skipped.
- Runtime smoke: all five views initialized, search/reset, inspector selection, checkbox staging/revert, playset diff selection and ContentDialog construction passed.
- Loaded 98 mods, 3 compatibility findings, 1 diagnostic finding and 3 built-in/saved playsets.
- Interactive Session 1: responding process, visible window titled CSM Skyve, native HWND 79630154, Microsoft.UI.Xaml.dll and Microsoft.WindowsAppRuntime.dll loaded.
- No recent CsmSkyve application error events during verification.
- Desktop shortcut targets bin\Release\net8.0-windows10.0.19041.0\win-x64\CsmSkyve.App.exe.
- Mods\disabled.txt SHA-256 remained 7B9A73BEDB0B8784DF68668331628BDED726804F6D5732D550A94AF70A3375A0.

No screenshot was captured. No game launch, live disabled-list write, playset application or save cloning was exercised against protected data. Disk mutation paths retain their Core implementations and existing test coverage. The runtime smoke stages and reverts in memory only.

An intermediate build encountered an executable lock after a premature launch. It was corrected by serializing stop, build, test, and launch. The final build is the clean 0-warning/0-error pass above.
