using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace DesktopProfiles
{
    internal static class AppLauncher
    {
        private const string FamilyName = "Claude_pzs8sxrjxfjjc";

        internal static void Open(DesktopApp app, string dataDirectory)
        {
            Open(app, dataDirectory, null);
        }

        internal static void Open(DesktopApp app, string dataDirectory, string workingDirectory)
        {
            if (app.IsTerminal)
            {
                CliLauncher.Open(app, dataDirectory, workingDirectory);
                return;
            }
            string executable = app.Id == "claude" ? ResolveClaudeExecutable() : AppCatalog.FindDesktopExecutable(app);
            if (String.IsNullOrEmpty(executable) || !File.Exists(executable))
                throw new InvalidOperationException(app.Name + " could not be found at its registered installation path.");
            string profile = dataDirectory == null ? null : NormalizePath(dataDirectory);
            string arguments = "";
            if (profile != null)
            {
                CheckBrowserPolicy(app.Name, executable, profile);
                Directory.CreateDirectory(profile);
                arguments = "--user-data-dir=\"" + profile + "\"";
                if (app.Id == "vscode")
                    arguments += " --extensions-dir=\"" + Path.Combine(profile, "extensions") + "\"";
            }

            string launchPath = executable;
            if (app.Id == "claude")
            {
                string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "WindowsApps", FamilyName, "claude-desktop.exe");
                if (File.Exists(alias)) launchPath = alias;
            }
            var start = new ProcessStartInfo
            {
                FileName = launchPath,
                WorkingDirectory = String.IsNullOrEmpty(workingDirectory)
                    ? Path.GetDirectoryName(executable) : Path.GetFullPath(workingDirectory),
                UseShellExecute = false,
                Arguments = arguments
            };
            try
            {
                // Chromium routes repeated launches to the running instance for that data directory.
                using (Process.Start(start)) { }
            }
            catch (Win32Exception error)
            {
                throw new InvalidOperationException(app.Name + " could not be started. " +
                    "Check whether the app opens from the Windows Start menu.", error);
            }
            if (profile == null)
                return;

            string owner;
            using (var identity = WindowsIdentity.GetCurrent())
                owner = identity.User.Value;
            int session;
            using (var current = Process.GetCurrentProcess())
                session = current.SessionId;

            var timer = Stopwatch.StartNew();
            do
            {
                if (UsesProfile(executable, profile, session, owner))
                    return;
                Thread.Sleep(500);
            } while (timer.Elapsed < TimeSpan.FromSeconds(25));

            throw new InvalidOperationException(app.Name + " did not confirm the requested profile directory at startup. " +
                "Check that the app supports separate profiles and that its policies allow them. If startup is slow, try again.");
        }

        private static void CheckBrowserPolicy(string name, string executable, string profile)
        {
            string policy;
            switch (Path.GetFileName(executable).ToLowerInvariant())
            {
                case "chrome.exe": policy = @"Software\Policies\Google\Chrome"; break;
                case "msedge.exe": policy = @"Software\Policies\Microsoft\Edge"; break;
                default: return;
            }
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    using (var root = RegistryKey.OpenBaseKey(hive, view))
                    using (var key = root.OpenSubKey(policy))
                    {
                        string mandatory = key == null ? null : key.GetValue("UserDataDir") as string;
                        if (!String.IsNullOrWhiteSpace(mandatory) &&
                            !String.Equals(mandatory.TrimEnd('\\', '/'), profile, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("A Windows policy (UserDataDir) sets a fixed profile directory for " +
                                name + " vor. The selected profile cannot be opened.");
                    }
        }

        // AppsFolder resolves the registered Anthropic package for this Windows user on every launch.
        // Its installation path also identifies the executable used by Electron's child processes.
        private static string ResolveClaudeExecutable()
        {
            string path = FindPackagedExecutable(FamilyName, "Claude", @"app\Claude.exe");
            if (path != null) return path;
            throw new InvalidOperationException("The Claude Desktop package could not be found. " +
                "Install the Windows version from claude.com/download.");
        }

        internal static string FindPackagedExecutable(string family, string appId, string relativeExecutable)
        {
            dynamic shell = null, folder = null, app = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
                folder = shell.NameSpace("shell:AppsFolder");
                app = folder.ParseName(family + "!" + appId);
                if (app != null && (string)app.ExtendedProperty("System.AppUserModel.PackageFamilyName") == family)
                {
                    string root = (string)app.ExtendedProperty("System.AppUserModel.PackageInstallPath");
                    if (!String.IsNullOrEmpty(root) && Path.IsPathRooted(root))
                    {
                        string executable = Path.Combine(root, relativeExecutable);
                        if (File.Exists(executable))
                            return executable;
                    }
                }
            }
            finally
            {
                ReleaseComObject((object)app);
                ReleaseComObject((object)folder);
                ReleaseComObject((object)shell);
            }
            return null;
        }

        private static void ReleaseComObject(object instance)
        {
            if (instance != null && Marshal.IsComObject(instance))
                Marshal.ReleaseComObject(instance);
        }

        private static bool UsesProfile(string executable, string profile, int session, string owner)
        {
            string query = "SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process " +
                "WHERE Name = '" + WqlString(Path.GetFileName(executable)) +
                "' AND CommandLine LIKE '%--type=renderer%' AND ExecutablePath = '" +
                WqlString(executable) + "' AND SessionId = " +
                session.ToString(CultureInfo.InvariantCulture);
            try
            {
                using (var search = new ManagementObjectSearcher(query))
                {
                    search.Options.EnsureLocatable = true;
                    search.Options.Timeout = TimeSpan.FromSeconds(3);
                    using (var processes = search.Get())
                    {
                        foreach (ManagementObject process in processes)
                        using (process)
                        {
                            if (!String.Equals((string)process["ExecutablePath"], executable, StringComparison.OrdinalIgnoreCase) ||
                                !IsProfileChild((string)process["CommandLine"], profile))
                                continue;
                            try
                            {
                                using (var result = process.InvokeMethod("GetOwnerSid", null, null))
                                {
                                    if (result != null && (uint)result["ReturnValue"] == 0 &&
                                        String.Equals((string)result["Sid"], owner, StringComparison.Ordinal))
                                        return true;
                                }
                            }
                            catch (ManagementException error)
                            {
                                if (error.ErrorCode != ManagementStatus.NotFound)
                                    throw;
                                // The helper exited between enumeration and the ownership check.
                            }
                        }
                    }
                }
            }
            catch (ManagementException error)
            {
                throw new InvalidOperationException("Windows could not verify the app profile. " +
                    "The WMI process query failed.", error);
            }
            return false;
        }

        private static string WqlString(string value)
        {
            return value.Replace("\\", "\\\\").Replace("'", "\\'");
        }

        private static bool IsProfileChild(string commandLine, string profile)
        {
            if (String.IsNullOrEmpty(commandLine) || commandLine.IndexOf("--user-data-dir=", StringComparison.Ordinal) < 0)
                return false;
            int count;
            IntPtr argv = CommandLineToArgvW(commandLine, out count);
            if (argv == IntPtr.Zero)
                return false;
            try
            {
                const string prefix = "--user-data-dir=";
                bool isRenderer = false, matchesDirectory = false;
                for (int i = 1; i < count; i++)
                {
                    string argument = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                    if (argument == "--type=renderer")
                        isRenderer = true;
                    if (argument.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        string value = argument.Substring(prefix.Length);
                        if (!String.IsNullOrEmpty(value) && Path.IsPathRooted(value))
                            matchesDirectory = String.Equals(NormalizePath(value), profile, StringComparison.OrdinalIgnoreCase);
                    }
                }
                return isRenderer && matchesDirectory;
            }
            finally { LocalFree(argv); }
        }

        private static string NormalizePath(string path)
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr CommandLineToArgvW(string commandLine, out int argumentCount);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);
    }
}
