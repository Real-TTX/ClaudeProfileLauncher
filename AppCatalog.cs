using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DesktopProfiles
{
    internal sealed class DesktopApp
    {
        internal readonly string Id;
        internal readonly string Name;
        internal readonly string CustomExecutable;

        internal DesktopApp(string id, string name, string customExecutable = null)
        {
            Id = id;
            Name = name;
            CustomExecutable = customExecutable;
        }
    }

    internal static class AppCatalog
    {
        private static readonly string AppDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopProfiles", "Apps");

        internal static List<DesktopApp> List()
        {
            var result = new List<DesktopApp> {
                new DesktopApp("claude", "Claude Desktop"), new DesktopApp("edge", "Microsoft Edge"),
                new DesktopApp("chrome", "Google Chrome"), new DesktopApp("vscode", "Visual Studio Code")
            };
            if (!Directory.Exists(AppDirectory)) return result;

            var custom = new List<DesktopApp>();
            foreach (string file in Directory.EnumerateFiles(AppDirectory, "*.app"))
            {
                Guid guid;
                string key = Path.GetFileNameWithoutExtension(file);
                if (!Guid.TryParseExact(key, "N", out guid)) continue;
                string[] fields = File.ReadAllLines(file);
                if (fields.Length != 2 || !ValidName(fields[0]) || !ValidExePath(fields[1])) continue;
                custom.Add(new DesktopApp("custom-" + key, fields[0], fields[1]));
            }
            result.AddRange(custom.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase));
            return result;
        }

        internal static DesktopApp AddCustom(string executablePath, string name)
        {
            return SaveCustom(null, executablePath, name);
        }

        internal static DesktopApp RelinkCustom(DesktopApp app, string newExe)
        {
            if (app == null || app.CustomExecutable == null)
                throw new ArgumentException("Nur selbst hinzugefügte Apps können neu verknüpft werden.");
            return SaveCustom(app, newExe, app.Name);
        }

        private static DesktopApp SaveCustom(DesktopApp previous, string executablePath, string name)
        {
            string path = Path.GetFullPath(executablePath);
            name = (name ?? "").Trim();
            if (!ValidName(name))
                throw new ArgumentException("Gib einen App-Namen mit 1 bis 60 sichtbaren Zeichen ein.");
            if (!ValidExePath(path) || !File.Exists(path))
                throw new ArgumentException("Wähle die vorhandene EXE-Datei der Desktop-App.");

            using (var gate = new Mutex(false, @"Local\DesktopProfiles.AppCatalog"))
            {
                try
                {
                    if (!gate.WaitOne(TimeSpan.FromSeconds(5)))
                        throw new IOException("Die App-Liste wird gerade bearbeitet. Versuche es erneut.");
                }
                catch (AbandonedMutexException) { }
                try
                {
                    var apps = List();
                    var owner = apps.Find(a => String.Equals(a.CustomExecutable, path, StringComparison.OrdinalIgnoreCase));
                    if (owner != null)
                    {
                        if (previous == null || previous.Id == owner.Id) return owner;
                        throw new ArgumentException("Diese EXE ist bereits mit einer anderen App verknüpft.");
                    }
                    var current = previous == null ? null : apps.Find(a => a.Id == previous.Id && a.CustomExecutable != null);
                    if (previous != null && current == null)
                        throw new InvalidOperationException("Die ursprüngliche App ist nicht mehr in der Liste enthalten.");
                    if (current == null && apps.Exists(a => String.Equals(a.Name, name, StringComparison.CurrentCultureIgnoreCase)))
                        throw new ArgumentException("Dieser App-Name ist bereits vergeben.");
                    if (!HasChromiumRuntime(path))
                        throw new ArgumentException("Neben dieser EXE wurde keine Chromium- oder Electron-Laufzeit gefunden. " +
                            "Wähle die Hauptanwendung aus ihrem Installationsordner.");
                    string key = current == null ? Guid.NewGuid().ToString("N") : current.Id.Substring("custom-".Length);
                    if (current != null) name = current.Name;
                    Directory.CreateDirectory(AppDirectory);
                    string temp = Path.Combine(AppDirectory, Guid.NewGuid().ToString("N") + ".tmp");
                    string file = Path.Combine(AppDirectory, key + ".app");
                    try
                    {
                        File.WriteAllLines(temp, new[] { name, path }, new UTF8Encoding(false));
                        if (current == null) File.Move(temp, file);
                        else File.Replace(temp, file, null);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                    return new DesktopApp("custom-" + key, name, path);
                }
                finally { gate.ReleaseMutex(); }
            }
        }

        private static bool ValidName(string name)
        {
            return !String.IsNullOrWhiteSpace(name) && name.Length <= 60 && !name.Any(char.IsControl);
        }

        private static bool ValidExePath(string path)
        {
            return !String.IsNullOrEmpty(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 &&
                Path.IsPathRooted(path) && String.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasChromiumRuntime(string executable)
        {
            string root = Path.GetDirectoryName(executable);
            // Browsers and VS Code place resources in a versioned subdirectory on Windows.
            return new[] { root }.Concat(Directory.EnumerateDirectories(root).Where(IsVersionDirectory)).Any(dir =>
                File.Exists(Path.Combine(dir, "icudtl.dat")) &&
                (File.Exists(Path.Combine(dir, "resources.pak")) || File.Exists(Path.Combine(dir, "chrome.dll")) ||
                 File.Exists(Path.Combine(dir, "msedge.dll")) || File.Exists(Path.Combine(dir, "resources", "app.asar"))));
        }

        private static bool IsVersionDirectory(string directory)
        {
            string name = Path.GetFileName(directory);
            Version version;
            return Version.TryParse(name, out version) ||
                (name.Length >= 8 && name.Length <= 40 && name.All(Uri.IsHexDigit));
        }

        internal static string FindDesktopExecutable(DesktopApp app)
        {
            if (app.CustomExecutable != null) return app.CustomExecutable;
            string relative, filename;
            switch (app.Id)
            {
                case "chrome": filename = "chrome.exe"; relative = @"Google\Chrome\Application"; break;
                case "edge": filename = "msedge.exe"; relative = @"Microsoft\Edge\Application"; break;
                case "vscode": filename = "Code.exe"; relative = "Microsoft VS Code"; break;
                default: throw new ArgumentException("Unbekannte Desktop-App.");
            }
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    using (var root = RegistryKey.OpenBaseKey(hive, view))
                    using (var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + filename))
                    {
                        string registered = key == null ? null : key.GetValue("") as string;
                        if (!String.IsNullOrEmpty(registered))
                        {
                            registered = registered.Trim('"');
                            if (String.Equals(Path.GetFileName(registered), filename, StringComparison.OrdinalIgnoreCase) &&
                                Path.IsPathRooted(registered) && File.Exists(registered)) return registered;
                        }
                    }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (string root in new[] { local, Path.Combine(local, "Programs"),
                Environment.GetEnvironmentVariable("ProgramW6432"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                if (String.IsNullOrEmpty(root)) continue;
                string path = Path.Combine(root, relative, filename);
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }
}
