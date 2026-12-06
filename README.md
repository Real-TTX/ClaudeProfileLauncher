# Desktop Profiles

Choose an account before opening a desktop app or a command-line tool on Windows. Keep separate Work and Personal profiles for the same app. Sign in directly in the app or terminal the first time you open a profile.

**[Download the Windows installer](https://github.com/Real-TTX/DesktopProfiles/releases/latest/download/DesktopProfiles-Setup.exe)** · [Portable ZIP and release notes](https://github.com/Real-TTX/DesktopProfiles/releases/latest)

## Install or update

Run **DesktopProfiles-Setup.exe** the first time. Open **Desktop Profiles** from the Windows Start menu, or run `desktop-profiles gui` in a new terminal to open the graphical account picker. Setup also supports upgrades from earlier versions. Windows **Installed apps** can uninstall the launcher while keeping your accounts.

For portable use, extract **DesktopProfiles-Windows.zip** and run **DesktopProfiles.exe**. In PowerShell, use `.\desktop-profiles.exe` from the extracted directory for the command-line interface.

Starting with version 1.2, the picker checks this repository’s latest stable GitHub release when it opens. Select **Updates** to check manually. When a newer version is available, choose **Install update**. The launcher downloads the Windows installer, verifies its size and SHA-256 digest, closes the picker and reopens the installed version after setup. Account names and profile folders carry over. From a portable copy, this action installs the update for your Windows user; to keep using portable mode, extract the latest ZIP yourself. Each target app has its own update channel.

## Open Claude Desktop or Claude Code

Select **Claude** and choose your account once. **Open desktop app** launches Claude Desktop. **Open CLI** starts Claude Code in the selected working folder. Both buttons stay available for the selected row. Double-clicking an account opens the desktop app.

Use **Add account…** to create a named account for both buttons. On first use, sign in to each tool with the intended Claude account. Each tool remembers its own session. When upgrading, existing desktop and CLI profiles with matching names are paired, ignoring case. Profiles that existed on just one side also appear in the list and keep their original data.

![One Claude account selected with Open desktop app and Open CLI available](https://raw.githubusercontent.com/Real-TTX/DesktopProfiles/main/docs/desktop.png)

## Open Codex CLI

Choose **Codex CLI**, select or add an account, choose the working folder and click **Open terminal**. The default account uses the tool’s existing configuration.

![Codex CLI with the working folder and Open terminal button](https://raw.githubusercontent.com/Real-TTX/DesktopProfiles/main/docs/launcher.png)

Named Claude Code profiles get a dedicated `CLAUDE_CONFIG_DIR`; named Codex profiles get a dedicated `CODEX_HOME`. Apps still run as your Windows user and can use shared resources such as project files and system services. Organization policies and the tool’s own authentication settings also apply. [Claude Code configuration](https://code.claude.com/docs/en/settings) · [Codex authentication](https://developers.openai.com/codex/auth/)

## Use the launcher from PowerShell or Command Prompt

```powershell
desktop-profiles apps
desktop-profiles add claude "Work"
desktop-profiles profiles claude-code
desktop-profiles open claude --profile "Work"
desktop-profiles open claude-code --profile "Work" --cwd .
```

The `claude` and `claude-code` commands use the same account names. For scripts using `--id`, get the ID from the target’s own `profiles` command; paired profiles from earlier versions can have different desktop and CLI IDs. Other app IDs such as `codex` and `edge` have their own account lists. Omit `--profile` to open the default account. Terminal launches use the shell’s current directory unless you supply `--cwd`. Run `desktop-profiles --help` for the command reference.

## Desktop apps

For Edge, Chrome, Visual Studio Code and custom apps, select the app and account, then **Launch desktop app**. You can also double-click the account. The default account opens the app’s usual profile. For a new named account, wait for the launcher to confirm the profile before signing in.

| App | Profile behavior |
| --- | --- |
| Claude Desktop | Opens the official Windows MSIX package. Existing accounts from the earlier **Claude-Konten** launcher appear automatically. |
| Microsoft Edge and Google Chrome | Each named account gets its own browser data directory. A mandatory browser policy may prescribe a fixed directory. |
| Visual Studio Code | Each named account gets its own user-data and extensions directories. |
| Other Chromium or Electron apps | Use **Add app…** to select the main executable. The app must honor `--user-data-dir`. If an update moves a custom executable, the picker lets you reconnect it to its existing profiles. |

Windows uses a shared handler for Claude Desktop sign-in links. If your browser offers **Log in with code**, use it and enter the code in the intended Claude window. [Claude sign-in help](https://support.claude.com/en/articles/13189465-log-in-to-your-claude-account)

## Local data

Per-app names and profile folders live under `%LOCALAPPDATA%\DesktopProfiles\Daten\<app-id>`. Claude Desktop profiles retain the original `%LOCALAPPDATA%\ClaudeKonten\` location. Custom app registrations live under `%LOCALAPPDATA%\DesktopProfiles\Apps`.

## Build and test

On Windows, run these commands from the repository root. Building the executables uses Windows PowerShell and the .NET Framework C# compiler. Building the setup package also requires the .NET SDK 9 or later and access to NuGet for the pinned WiX toolset.

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\Build.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\Run.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\Package.ps1
```

GitHub Actions builds and tests pushes and pull requests on Windows. Pushing a version tag publishes the setup executable and portable ZIP under Releases.
