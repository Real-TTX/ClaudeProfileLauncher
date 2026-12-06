# Claude Profile Launcher

Claude Profile Launcher is an independent Windows launcher for people who use multiple Claude accounts. Choose a profile such as Work or Personal, then open Claude Desktop or Claude Code. The launcher also supports other desktop apps and command-line tools.

**[Download the Windows installer](https://github.com/Real-TTX/ClaudeProfileLauncher/releases/latest/download/ClaudeProfileLauncher-Setup.exe)** · [Portable ZIP and release notes](https://github.com/Real-TTX/ClaudeProfileLauncher/releases/latest)

## Install or update

Run **ClaudeProfileLauncher-Setup.exe**. Open **Claude Profile Launcher** from the Windows Start menu, or run `claude-profile-launcher gui` in a new terminal. Windows **Installed apps** can uninstall the launcher while keeping your accounts.

**Upgrading from Desktop Profiles 1.3 or earlier?** Close the old launcher and run the new installer once. It upgrades the existing installation in place and keeps your profiles. Older updaters expect the original repository address. From version 1.4 onward, **Updates** checks the renamed repository. Existing scripts can keep using the `desktop-profiles` command.

For portable use, extract **ClaudeProfileLauncher-Windows.zip** and run **ClaudeProfileLauncher.exe** to open the picker. In PowerShell, run `.\claude-profile-launcher.exe` from the extracted directory to use the command-line interface.

The picker checks GitHub for a new stable release when it opens. You can also select **Updates** to check manually. Choose **Install update** to download the installer, verify its size and SHA-256 digest, and reopen the updated launcher. Updating this way from a portable copy installs the launcher for your Windows user. To keep using it in portable mode, extract the latest ZIP instead.

## Open Claude Desktop or Claude Code

Select **Claude** and choose your account once. **Open desktop app** launches Claude Desktop. **Open CLI** starts Claude Code in the selected working folder. Both buttons stay available for the selected row. Double-clicking an account opens the desktop app.

Use **Add account…** to create a named account for both buttons. On first use, sign in to each tool with the intended Claude account. Each tool remembers its own session. When upgrading, existing desktop and CLI profiles with matching names are paired, ignoring case. Profiles that existed on just one side also appear in the list and keep their original data.

![One Claude account selected with Open desktop app and Open CLI available](https://raw.githubusercontent.com/Real-TTX/ClaudeProfileLauncher/main/docs/desktop.png)

## Open Codex CLI

Choose **Codex CLI**, select or add an account, choose the working folder and click **Open terminal**. The default account uses the tool’s existing configuration.

![Codex CLI with the working folder and Open terminal button](https://raw.githubusercontent.com/Real-TTX/ClaudeProfileLauncher/main/docs/launcher.png)

Named Claude Code profiles get a dedicated `CLAUDE_CONFIG_DIR`; named Codex profiles get a dedicated `CODEX_HOME`. Apps still run as your Windows user and can use shared resources such as project files and system services. Organization policies and the tool’s own authentication settings also apply. [Claude Code configuration](https://code.claude.com/docs/en/settings) · [Codex authentication](https://developers.openai.com/codex/auth/)

## Use the launcher from PowerShell or Command Prompt

```powershell
claude-profile-launcher apps
claude-profile-launcher add claude "Work"
claude-profile-launcher profiles claude-code
claude-profile-launcher open claude --profile "Work"
claude-profile-launcher open claude-code --profile "Work" --cwd .
```

The `claude` and `claude-code` targets use the same account names. For scripts using `--id`, get the ID from the target’s own `profiles` command. Paired profiles from earlier versions can have different desktop and CLI IDs. Other app IDs such as `codex` and `edge` have their own account lists. Omit `--profile` to open the default account. Terminal launches use the shell’s current directory unless you supply `--cwd`. Run `claude-profile-launcher --help` for the command reference.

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
