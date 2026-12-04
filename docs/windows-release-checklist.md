# Windows release checklist

Run these on a disposable Windows VM or test PC before shipping. The Windows CI job compiles both desktop editions and runs fixture tests; it does not verify accounts, desktop interactions, or installer upgrades.

- Run `powershell -NoProfile -ExecutionPolicy Bypass -File .\Test.ps1`. Ensure it passes without Codex, Antigravity or Claude installed.
- Build the portable and installer outputs using `Build.ps1 -Portable -Installer` with the expected signed Inno Setup compiler. Check hashes against the generated checksum files and test the exact release files.
- Launch the portable and installed builds from a fresh Windows 10/11 user profile. With no providers installed, each card should show what is missing, not hang on Connecting. Check tray restore, F5, reopen/single instance, keyboard focus, and window sizing at 100%, 125%, and 150% DPI.
- With authorized test subscriptions, compare each card to its provider's own screen: sign-in and sign-out, quota windows, exact reset converted to local time, and no-reset states. For Claude, include the supported installation variants, test multiple Windows timezones, and confirm matching cached resets do not override live timestamps. If a provider only gives percentages, confirm availability is stated without inventing a reset.
- Check offline and provider restart recovery. Verify auto refresh slows down on failure, manual refresh retries without overlapping, and background CLI starts are bounded while the widget is in the tray.
- Install v1.0.3, change settings, and upgrade. Verify settings and shortcuts survive, restart works, and uninstall cleans up the shipped files. In a disposable VM, test a cancelled/failed upgrade and recovery; the current installer can remove the old version before the replacement is committed. Verify no stale shortcuts or missing previous installation without a recovery path.
- If claiming 32-bit Windows or mixed-DPI multi-monitor support, test those explicitly. The WinForms tray bridge, DPI boundaries, and installer are not covered by compilation.

Do not mark a Windows smoke case passed unless it was run. Do not use personal provider credentials in CI or ship the fixtures as runtime dependencies.
