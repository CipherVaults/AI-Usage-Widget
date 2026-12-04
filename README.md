<p align="center">
  <img src="assets/icon.png" width="96" height="96" alt="AI Usage Widget icon">
</p>

<h1 align="center">AI Usage Widget</h1>

<p align="center">
  See how much of your Codex, Antigravity, and Claude quota is left and when it resets, without leaving your work.
</p>

<p align="center">
  <a href="https://github.com/CipherVaults/AI-Usage-Widget/releases/latest"><strong>Download for Windows</strong></a> ·
  <a href="#provider-setup">Provider setup</a> ·
  <a href="#troubleshooting">Troubleshooting</a>
</p>

<p align="center">
  <img src="assets/social-preview.png" alt="AI Usage Widget dashboard showing provider quota cards" width="760">
</p>

## Download

Open the [latest release](https://github.com/CipherVaults/AI-Usage-Widget/releases/latest) and choose:

| Edition | When to choose it |
| --- | --- |
| **Setup** | Installs for your Windows user without admin rights. Adds a Start menu shortcut and an entry in Installed apps. |
| **Portable** | Runs directly from the executable. Keep it in a writable folder; it stores its settings beside the executable. |

Requires Windows 10 or 11 with .NET Framework 4.8. Install only the provider clients you use. The widget itself doesn’t include them.

Each Windows download has a matching SHA-256 checksum file on the release page. To verify a download, run the following in PowerShell and compare the hash shown with the one in the matching checksum file:

```powershell
Get-FileHash ".\AI.Usage.Widget.Portable.v1.0.4.exe" -Algorithm SHA256
Get-Content ".\AI.Usage.Widget.Portable.v1.0.4.exe.sha256"
```

Replace the example filename with the one you downloaded.

## Provider setup

| Provider | What you need | What the widget shows |
| --- | --- | --- |
| **OpenAI Codex** | The Codex desktop app or Windows CLI, signed in with ChatGPT | Primary, weekly, and model-specific quota windows when Codex reports them |
| **Google Antigravity** | The Antigravity desktop app running and signed in | Quota windows reported by its local background service, including 5-hour and weekly model pools |
| **Anthropic Claude** | Claude Code for Windows, signed in with your Claude subscription | Session, weekly, and model-specific limits when Claude Code reports them; Claude Desktop alone isn’t enough |

Each card shows the percentage **remaining**, not used. Bars turn amber at 25% or less and red at 10% or less. Collapse cards you don’t need, pin the window above others, or use **Close to tray** to keep it running in the background.

Countdowns update every two seconds. Provider data is checked again about 30 seconds after a successful check; failed checks back off for 5 to 60 seconds. Use **Refresh** or **F5** to retry without waiting for the next scheduled check.

## Upgrade or uninstall

- **Upgrade the installed app:** Exit the widget from the tray, then run the new Setup file. Setup uninstalls the previous version first and keeps your widget settings.
- **Remove the installed app and its data:** Go to **Settings → Apps → Installed apps → AI Usage Widget → Uninstall**. This removes the installed program, its shortcuts, its Windows app entry, and widget-owned settings and temporary settings files. It doesn’t touch provider apps, provider accounts, or unrelated files.
- **Remove a portable copy:** Exit it, then delete its executable and the adjacent `AI Usage Widget.settings.json` file if present. The installed app’s uninstaller doesn’t manage portable copies.

## Troubleshooting

| What you see | What to do |
| --- | --- |
| **Claude shows a percentage but says Reset N/A** | Claude reported usage but the widget couldn’t determine a reliable reset time. The percentage is still usable. Check `/usage` in Claude Code for any reset details Claude provides. The widget won’t guess a countdown. |
| **Claude is unavailable** | Make sure Claude Code for Windows is installed and signed in. Open it and run `/usage`, then refresh the widget. |
| **Codex is unavailable** | Open Codex and verify you’re signed in with ChatGPT. Refresh the widget after signing in. |
| **Antigravity is unavailable** | Open the Antigravity desktop app, verify you’re signed in, and leave it running while you refresh. |
| **A provider is marked Stale** | The latest check failed and the card is showing the last available reading. Check the provider and press **F5**. |

When reporting a problem, include the widget version from **About**, your Windows version, the provider, and the error text. Don’t include credentials or raw provider configuration files. [Open an issue](https://github.com/CipherVaults/AI-Usage-Widget/issues/new).

## How it works and what stays local

The widget has no telemetry and doesn’t ask for passwords, API keys, or OAuth tokens. It gets quota data through the local Codex app server, Antigravity’s local background service, or Claude Code’s built-in usage command. Claude can fall back to locally cached usage when available; a fresh matching cache can also fill a missing reset time. Provider clients may still contact their own services as part of normal operation.

The widget runs without elevation, limits the size of provider responses, and writes its settings atomically. See [QuotaSources.cs](app/QuotaSources.cs) and [ClaudeQuota.cs](app/ClaudeQuota.cs) for implementation details.

## Build and test

Build on Windows with the .NET Framework 4.x compiler. Building the installer also requires Inno Setup 6.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -Portable
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -Installer
```

Build outputs and checksums go into `release/`. The [Windows CI workflow](.github/workflows/windows-validation.yml) covers quota fixtures, packaging, GUI launch, upgrade, and uninstall. Fixture tests do not need provider accounts. See the [Windows release checklist](docs/windows-release-checklist.md) for additional live-provider and desktop checks.

## Credits

Created by **Mohamed Sayed** and published by **CipherVaults**. Released under the [MIT License](LICENSE).
