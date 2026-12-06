using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopProfiles
{
    internal static class CliLauncher
    {
        private const string ShimVariable = "DESKTOPPROFILES_CLI_SHIM";
        private static readonly string[] ClaudeOverrides = {
            "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "ANTHROPIC_PROFILE",
            "ANTHROPIC_ORGANIZATION_ID", "ANTHROPIC_WORKSPACE_ID", "ANTHROPIC_SERVICE_ACCOUNT_ID",
            "ANTHROPIC_FEDERATION_RULE_ID", "ANTHROPIC_IDENTITY_TOKEN", "ANTHROPIC_IDENTITY_TOKEN_FILE",
            "ANTHROPIC_AWS_API_KEY", "ANTHROPIC_FOUNDRY_API_KEY", "ANTHROPIC_FOUNDRY_AUTH_TOKEN",
            "CLAUDE_CODE_OAUTH_TOKEN", "CLAUDE_CODE_OAUTH_TOKEN_FILE_DESCRIPTOR", "CLAUDE_CODE_OAUTH_TOKEN_FILE",
            "CLAUDE_CODE_OAUTH_REFRESH_TOKEN", "CLAUDE_CODE_OAUTH_SCOPES", "CLAUDE_CODE_API_KEY_FILE_DESCRIPTOR",
            "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY",
            "CLAUDE_CODE_USE_ANTHROPIC_AWS", "CLAUDE_CODE_USE_ANTHROPIC_GOOGLE_CLOUD", "CLAUDE_CODE_USE_MANTLE"
        };
        private static readonly string[] CodexOverrides = {
            "CODEX_API_KEY", "CODEX_ACCESS_TOKEN", "OPENAI_API_KEY", "OPENAI_BASE_URL",
            "OPENAI_FEDERATION_RULE_ID", "OPENAI_IDENTITY_TOKEN_FILE", "OPENAI_IDENTITY_TOKEN_SOURCE",
            "OPENAI_SPIFFE_AUDIENCE", "OPENAI_SPIFFE_ID", "OPENAI_WORKLOAD_IDENTITY_CONTEXT",
            "CODEX_SQLITE_HOME"
        };

        internal static void Open(DesktopApp app, string dataDirectory, string workingDirectory)
        {
            string executable = FindCommand(app);
            if (executable == null)
                throw new InvalidOperationException(app.Name + " could not be found. Install the Windows CLI or add its command to PATH.");
            string cwd = ResolveWorkingDirectory(workingDirectory);
            bool shim = Path.GetExtension(executable).Equals(".cmd", StringComparison.OrdinalIgnoreCase);
            if (shim && cwd.StartsWith(@"\\", StringComparison.Ordinal))
                throw new InvalidOperationException("The .cmd installation of " + app.Name +
                    " needs a drive-letter working directory. Choose a mapped drive or install the native CLI for UNC paths.");
            string runner = shim ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : executable;
            // The shim path is expanded once inside quotes. The command itself is constant, even for
            // install folders containing spaces, %, ! or &. Native executables bypass cmd entirely.
            string command = "\"" + runner + "\"";
            if (shim) command += " /d /v:off /s /c \"\"%" + ShimVariable + "%\"\"";

            var environment = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (dataDirectory != null || shim)
            {
                bool claude = app.Id == "claude-code";
                var omitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (dataDirectory != null) omitted.UnionWith(claude ? ClaudeOverrides : CodexOverrides);
                foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
                    if (!omitted.Contains((string)item.Key))
                        environment[(string)item.Key] = (string)item.Value;
                if (dataDirectory != null)
                {
                    string profile = Directory.CreateDirectory(Path.GetFullPath(dataDirectory)).FullName;
                    environment[claude ? "CLAUDE_CONFIG_DIR" : "CODEX_HOME"] = profile;
                    if (claude)
                        environment["ANTHROPIC_CONFIG_DIR"] = Directory.CreateDirectory(Path.Combine(profile, "anthropic")).FullName;
                }
                if (shim) environment[ShimVariable] = executable;
            }
            StartConsole(runner, command, cwd, environment, app.Name);
        }

        private static string ResolveWorkingDirectory(string requested)
        {
            string cwd = String.IsNullOrEmpty(requested) ? Environment.CurrentDirectory : Path.GetFullPath(requested);
            if (String.IsNullOrEmpty(requested) && new[] {
                AppDomain.CurrentDomain.BaseDirectory, Environment.SystemDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            }.Any(folder => String.Equals(folder.TrimEnd('\\'), cwd.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                cwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!Directory.Exists(cwd))
                throw new DirectoryNotFoundException("The selected working directory does not exist: " + cwd);
            return cwd;
        }

        private static string FindCommand(DesktopApp app)
        {
            string name = app.Id == "claude-code" ? "claude" : "codex";
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').ToList();
            directories.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
            if (app.Id == "codex") directories.Add(Path.Combine(local, "Programs", "OpenAI", "Codex", "bin"));
            directories.Add(Path.Combine(local, "Microsoft", "WinGet", "Links"));
            directories.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            foreach (string entry in directories)
            {
                string dir = entry.Trim().Trim('"');
                if (dir.Length == 0 || dir.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
                    !Path.IsPathRooted(dir) || Path.GetPathRoot(dir).Length < 3) continue;
                foreach (string extension in new[] { ".exe", ".cmd" })
                {
                    string file = Path.Combine(dir, name + extension);
                    if (File.Exists(file)) return Path.GetFullPath(file);
                }
            }
            return app.Id == "codex" ? AppLauncher.FindPackagedExecutable(
                "OpenAI.Codex_2p2nqsd0c76g0", "App", @"app\resources\codex.exe") : null;
        }

        // A fresh console gives the TUI its own keyboard, screen and lifetime. Windows chooses
        // the user's configured console host. No handles or standard streams are redirected.
        private static void StartConsole(string executable, string command, string cwd,
            SortedDictionary<string, string> variables, string title)
        {
            IntPtr block = IntPtr.Zero;
            try
            {
                if (variables.Count > 0)
                {
                    var entries = new StringBuilder();
                    foreach (var pair in variables)
                        entries.Append(pair.Key).Append('=').Append(pair.Value).Append('\0');
                    // StringToHGlobalUni adds the second NUL required by CreateProcessW.
                    block = Marshal.StringToHGlobalUni(entries.ToString());
                }
                var startup = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfo)), Title = title };
                ProcessInfo process;
                const int NewConsole = 0x10, UnicodeEnvironment = 0x400;
                if (!CreateProcessW(executable, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero,
                    false, NewConsole | UnicodeEnvironment, block, cwd, ref startup, out process))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not open a console for " + title + ".");
                CloseHandle(process.Thread);
                CloseHandle(process.Process);
            }
            finally { if (block != IntPtr.Zero) Marshal.FreeHGlobal(block); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            internal int Size;
            internal string Reserved, Desktop, Title;
            internal int X, Y, Width, Height, ConsoleColumns, ConsoleRows, Fill, Flags;
            internal short ShowWindow, ReservedSize;
            internal IntPtr ReservedBytes, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            internal IntPtr Process, Thread;
            internal int ProcessId, ThreadId;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool CreateProcessW(string file, StringBuilder command, IntPtr processAttributes,
            IntPtr threadAttributes, bool inheritHandles, int flags, IntPtr environment, string directory,
            ref StartupInfo startup, out ProcessInfo process);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
