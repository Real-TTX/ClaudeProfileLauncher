using System;
using System.Diagnostics;
using System.IO;

namespace DesktopProfiles
{
    internal static class Installer
    {
        internal static void Install()
        {
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            string setup = Path.Combine(directory, "DesktopProfiles-Setup.exe");
            if (!File.Exists(setup))
            {
                string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "DesktopProfiles");
                if (String.Equals(directory.TrimEnd(Path.DirectorySeparatorChar), installed, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(Path.Combine(installed, "desktop-profiles.exe"))) return;
                throw new FileNotFoundException("Download DesktopProfiles-Setup.exe from the release and run it to install Desktop Profiles.");
            }

            var start = new ProcessStartInfo(setup, "/install /quiet /norestart") { UseShellExecute = false };
            using (Process process = Process.Start(start))
            {
                process.WaitForExit();
                if (process.ExitCode != 0 && process.ExitCode != 3010)
                    throw new InvalidOperationException("Setup failed with exit code " + process.ExitCode
                        + ". Close Desktop Profiles and run DesktopProfiles-Setup.exe to see the installer details.");
            }
        }
    }
}
