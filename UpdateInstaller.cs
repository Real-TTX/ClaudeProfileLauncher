using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace DesktopProfiles
{
    internal static class UpdateInstaller
    {
        private const string SetupName = UpdateService.SetupName;
        private const string HelperName = "ClaudeProfileLauncher.Update.exe";
        // Keep the installed executable identities so v1.3 helpers can verify and restart v1.4.
        private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        private static readonly string Updates = Path.Combine(Local, "DesktopProfiles", "Updates");
        private static readonly string InstallDir = Path.Combine(Local, "Programs", "DesktopProfiles");
        private static readonly string InstalledGui = Path.Combine(InstallDir, "DesktopProfiles.exe");

        internal static void Start(string setupPath, Version version, string sha256)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(setupPath));
            if (!IsAttempt(directory) || !SamePath(setupPath, Path.Combine(directory, SetupName)) ||
                !ValidProof(version, sha256) || IsLink(setupPath))
                throw new InvalidDataException("The update package is invalid. Check for updates again.");
            EnsureInstalledFilesAreFree();
            string helper = Path.Combine(directory, HelperName);
            File.Copy(Assembly.GetExecutingAssembly().Location, helper, false);
            try
            {
                using (var caller = Process.GetCurrentProcess())
                {
                    string arguments = String.Format(CultureInfo.InvariantCulture, "--apply-update {0} {1} {2} {3}",
                        caller.Id, caller.StartTime.ToUniversalTime().Ticks, version.ToString(3), sha256);
                    using (Process.Start(new ProcessStartInfo(helper, arguments) {
                        UseShellExecute = false, WorkingDirectory = directory })) { }
                }
            }
            catch { TryDelete(helper); throw; }
        }

        // Runs from a disposable copy so Windows Installer can replace both installed executables.
        internal static int Apply(string[] args)
        {
            string source = Assembly.GetExecutingAssembly().Location;
            string directory = Path.GetDirectoryName(source);
            int pid;
            long startTicks;
            Version target;
            if (args.Length != 5 || args[0] != "--apply-update" || !IsAttempt(directory) ||
                !SamePath(source, Path.Combine(directory, HelperName)) || IsLink(source) ||
                !Int32.TryParse(args[1], out pid) || pid <= 0 || !Int64.TryParse(args[2], out startTicks) ||
                startTicks <= 0 || !Version.TryParse(args[3], out target) || !ValidProof(target, args[4])) return 2;

            string setup = Path.Combine(directory, SetupName);
            try
            {
                WaitForCaller(pid, startTicks);
                using (new FileStream(Path.Combine(Updates, "install.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose))
                {
                    if (!File.Exists(InstalledGui) || ReadVersion(InstalledGui) < target)
                    {
                        EnsureInstalledFilesAreFree();
                        int exit = RunVerifiedSetup(setup, target, args[4]);
                        if (exit == 3010 || exit == 1641)
                        {
                            Notify("Windows needs a restart to finish updating Claude Profile Launcher.", MessageBoxIcon.Information);
                            return 0;
                        }
                        if (exit != 0) throw new InvalidOperationException("Setup returned exit code " + exit +
                            ". You can retry from the launcher or run setup from the GitHub release.");
                    }
                    if (!File.Exists(InstalledGui) || ReadVersion(InstalledGui) < target)
                        throw new IOException("Setup finished, but the updated launcher could not be found.");
                }
                TryDelete(setup);
                using (Process.Start(new ProcessStartInfo(InstalledGui) {
                    WorkingDirectory = InstallDir, UseShellExecute = false })) { }
                return 0;
            }
            catch (Exception ex)
            {
                Notify("Claude Profile Launcher could not finish the update.\n\n" + ex.Message, MessageBoxIcon.Warning);
                return 1;
            }
            finally { TryDelete(setup); }
        }

        private static int RunVerifiedSetup(string setup, Version target, string digest)
        {
            if (IsLink(setup)) throw new InvalidDataException("The downloaded setup file has changed.");
            Process installer;
            // Hold the read handle until Windows has opened the verified executable for execution.
            using (var file = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var hash = SHA256.Create())
            {
                string actual = BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
                if (!String.Equals(actual, digest, StringComparison.OrdinalIgnoreCase) || ReadVersion(setup) != target)
                    throw new InvalidDataException("The installer does not match the selected GitHub release.");
                installer = Process.Start(new ProcessStartInfo(setup, "/install /passive /norestart") {
                    WorkingDirectory = Path.GetDirectoryName(setup), UseShellExecute = false });
            }
            using (installer) { installer.WaitForExit(); return installer.ExitCode; }
        }

        private static Version ReadVersion(string path)
        {
            var file = FileVersionInfo.GetVersionInfo(path);
            return new Version(file.FileMajorPart, file.FileMinorPart, file.FileBuildPart);
        }

        private static bool ValidProof(Version target, string digest)
        {
            if (target == null || target.Build < 0 || target.Revision >= 0 || digest == null || digest.Length != 64)
                return false;
            foreach (char c in digest) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        private static void WaitForCaller(int pid, long startTicks)
        {
            Process caller;
            try { caller = Process.GetProcessById(pid); }
            catch (ArgumentException) { return; }
            using (caller)
            {
                try
                {
                    if (caller.StartTime.ToUniversalTime().Ticks == startTicks && !caller.WaitForExit(30000))
                        throw new IOException("Close the account picker and try the update again.");
                }
                catch (InvalidOperationException) { /* The caller has already exited. */ }
            }
        }

        private static void EnsureInstalledFilesAreFree()
        {
            using (var caller = Process.GetCurrentProcess())
            {
                foreach (string name in new[] { "DesktopProfiles", "desktop-profiles", "claude-profile-launcher" })
                foreach (var process in Process.GetProcessesByName(name))
                using (process)
                {
                    if (process.Id == caller.Id) continue;
                    string image;
                    try { image = process.MainModule.FileName; }
                    catch (InvalidOperationException) { continue; }
                    catch (Win32Exception) { continue; }
                    if (SamePath(image, Path.Combine(InstallDir, name + ".exe")))
                        throw new IOException("Another copy of Claude Profile Launcher is running. Close the other launcher or let its command finish, then try again.");
                }
            }
        }

        // On the next launch, remove the helper left by Windows' running-executable lock.
        internal static void CleanStaleHelpers()
        {
            try
            {
                if (!Directory.Exists(Updates) || IsLink(Updates)) return;
                foreach (string directory in Directory.GetDirectories(Updates))
                {
                    if (!IsAttempt(directory)) continue;
                    string setup = Path.Combine(directory, SetupName);
                    string helper = Path.Combine(directory, HelperName);
                    string oldSetup = Path.Combine(directory, "DesktopProfiles-Setup.exe");
                    string oldHelper = Path.Combine(directory, "DesktopProfiles.Update.exe");
                    bool stale = Directory.GetLastWriteTimeUtc(directory) < DateTime.UtcNow.AddDays(-7);
                    if (!stale && !File.Exists(helper) && !File.Exists(oldHelper)) continue;
                    string[] downloads = { setup, setup + ".part", oldSetup, oldSetup + ".part" };
                    if (stale) foreach (string file in downloads) TryDelete(file);
                    if (Array.Exists(downloads, File.Exists)) continue;
                    TryDelete(helper);
                    TryDelete(oldHelper);
                    try { Directory.Delete(directory); } catch (IOException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool IsAttempt(string directory)
        {
            Guid guid;
            return directory != null && Guid.TryParseExact(Path.GetFileName(directory), "N", out guid) &&
                SamePath(Path.GetDirectoryName(directory), Updates) && Directory.Exists(directory) &&
                !IsLink(Updates) && !IsLink(directory);
        }

        private static bool SamePath(string a, string b)
        {
            return a != null && b != null && String.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLink(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }

        private static void Notify(string message, MessageBoxIcon icon)
        {
            MessageBox.Show(message, "Claude Profile Launcher update", MessageBoxButtons.OK, icon);
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
