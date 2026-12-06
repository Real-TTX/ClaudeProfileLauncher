using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DesktopProfiles
{
    internal static class Installer
    {
        internal static void Install()
        {
            string source = Assembly.GetExecutingAssembly().Location;
            string installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "DesktopProfiles");
            string menuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string target = Path.Combine(installDir, "DesktopProfiles.exe");
            string shortcut = Path.Combine(menuDir, "Desktop Profiles.lnk");
            Directory.CreateDirectory(installDir);
            Directory.CreateDirectory(menuDir);

            using (AcquireLock(installDir))
            {
                if (IsInstalledAppRunning(target))
                    throw new InvalidOperationException("Schließe Desktop Profiles und starte die Installation erneut. Deine App-Fenster können geöffnet bleiben.");

                string id = Guid.NewGuid().ToString("N");
                string stagedExe = Path.Combine(installDir, ".update-" + id + ".tmp");
                string stagedLink = Path.Combine(menuDir, ".DesktopProfiles-" + id + ".lnk");
                try
                {
                    CreateShortcut(stagedLink, target);
                    if (!String.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(source, stagedExe);
                        Publish(stagedExe, target);
                    }
                    Publish(stagedLink, shortcut);
                }
                finally
                {
                    File.Delete(stagedExe);
                    File.Delete(stagedLink);
                }
            }
        }

        private static FileStream AcquireLock(string directory)
        {
            try
            {
                return new FileStream(Path.Combine(directory, ".install.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
            }
            catch (IOException ex)
            {
                throw new IOException("Das Installationsverzeichnis ist belegt. Warte, bis die laufende Installation beendet ist, und versuche es erneut.", ex);
            }
        }

        private static bool IsInstalledAppRunning(string target)
        {
            int currentId;
            using (Process current = Process.GetCurrentProcess()) { currentId = current.Id; }
            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(target)))
            {
                using (process)
                {
                    try
                    {
                        if (process.Id != currentId && String.Equals(process.MainModule.FileName, target,
                            StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch (InvalidOperationException) { } // The process has already exited.
                    catch (Win32Exception) { } // Other Windows users may have processes with the same name.
                }
            }
            return false;
        }

        private static void CreateShortcut(string path, string target)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            try
            {
                dynamic shortcut = shell.CreateShortcut(path);
                try
                {
                    shortcut.TargetPath = target;
                    shortcut.WorkingDirectory = Path.GetDirectoryName(target);
                    shortcut.Description = "Apps mit getrennten lokalen Profilen starten";
                    shortcut.IconLocation = target + ",0";
                    shortcut.Save();
                }
                finally { Marshal.FinalReleaseComObject((object)shortcut); }
            }
            finally { Marshal.FinalReleaseComObject((object)shell); }
        }

        private static void Publish(string staged, string destination)
        {
            if (File.Exists(destination)) File.Replace(staged, destination, null);
            else File.Move(staged, destination);
        }
    }
}
