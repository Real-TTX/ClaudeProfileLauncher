using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace DesktopProfiles
{
    internal static class CliTests
    {
        private static string Run(string root, int expected, params string[] args)
        {
            using (var output = new StringWriter())
            using (var error = new StringWriter())
            {
                int actual = CliProgram.Run(args, root, output, error);
                if (actual != expected)
                    throw new Exception("Unexpected exit code " + actual + " for " + args[0] + ". " + error);
                if (actual != 0 && error.ToString().Length == 0) throw new Exception("Missing error message.");
                return output.ToString();
            }
        }

        private static void Check(bool success, string message)
        {
            if (!success) throw new Exception(message);
        }

        private static void VerifyTerminal(string root, string app, string key, string work)
        {
            Environment.SetEnvironmentVariable("DESKTOP_PROFILES_TEST_KEY", key);
            Environment.SetEnvironmentVariable(app == "claude-code" ? "CLAUDE_CODE_OAUTH_TOKEN" : "OPENAI_API_KEY",
                "desktop-profiles-test-only");
            string inherited = Path.Combine(root, "Default " + app);
            Directory.CreateDirectory(inherited);
            Environment.SetEnvironmentVariable(key, inherited);
            string id = Run(root, 0, "add", app, "Work account").Trim();
            Check(Run(root, 0, "profiles", app).Contains(id + "\tWork account"), "Account missing from list.");
            Run(root, 2, "add", app, "Work account");
            Run(root, 2, "open", app, "--id", id, "--profile", "Work account");
            Run(root, 2, "open", app, "--profile", "Missing");
            var profile = ProfileStore.ForApp(root, app).Load().Find(p => p.Id == id);
            string marker = Path.Combine(work, app + "-named");
            Environment.SetEnvironmentVariable("DESKTOP_PROFILES_TEST_MARKER", marker);
            Run(root, 0, "open", app, "--profile", "Work account", "--cwd", work);
            VerifyProbe(marker, profile.DataDirectory, work, false);
            Check(Environment.GetEnvironmentVariable(key) == inherited, "Launch changed the parent environment.");
            marker = Path.Combine(work, app + "-default");
            Environment.SetEnvironmentVariable("DESKTOP_PROFILES_TEST_MARKER", marker);
            Run(root, 0, "open", app, "--cwd", work);
            VerifyProbe(marker, inherited, work, true);
        }

        private static void VerifyProbe(string marker, string expectedProfile, string work, bool expectTestOverride)
        {
            var clock = Stopwatch.StartNew();
            while (!File.Exists(marker) && clock.ElapsedMilliseconds < 10000) Thread.Sleep(50);
            var lines = File.ReadAllLines(marker);
            Check(lines.Length == 4 && lines[0] == expectedProfile && lines[1] == work &&
                lines[2] == "True" && lines[3] == expectTestOverride.ToString(),
                "The terminal must receive the selected profile, working directory, console and authentication environment.");
        }

        private static void VerifyLegacyClaudeId(string local, string work)
        {
            const string desktopId = "0123456789abcdef0123456789abcdef";
            const string cliId = "fedcba9876543210fedcba9876543210";
            string desktopRoot = Path.Combine(local, "ClaudeKonten");
            string cliRoot = Path.Combine(local, "DesktopProfiles", "Daten", "claude-code");
            Directory.CreateDirectory(Path.Combine(desktopRoot, "Konten"));
            Directory.CreateDirectory(Path.Combine(cliRoot, "Konten"));
            File.WriteAllText(Path.Combine(desktopRoot, "Konten", desktopId + ".txt"), "Company");
            File.WriteAllText(Path.Combine(cliRoot, "Konten", cliId + ".txt"), "Company");
            Check(Run(local, 0, "profiles", "claude").Contains(desktopId + "\tCompany"), "Lost a legacy desktop ID.");
            Check(Run(local, 0, "profiles", "claude-code").Contains(cliId + "\tCompany"), "Lost a legacy terminal ID.");
            var desktop = ProfileStore.ForApp(local, "claude");
            desktop.SaveName(desktop.Load().Single(p => p.Id == desktopId), "Renamed");
            Run(local, 2, "add", "claude-code", "Renamed");
            string created = Run(local, 0, "add", "claude-code", "From terminal").Trim();
            Check(created.Length > 0 && Run(local, 0, "profiles", "claude").Contains("\tFrom terminal"),
                "A CLI-created account is missing from the desktop account list.");
            string marker = Path.Combine(work, "legacy-claude-code-id");
            Environment.SetEnvironmentVariable("DESKTOP_PROFILES_TEST_KEY", "CLAUDE_CONFIG_DIR");
            Environment.SetEnvironmentVariable("DESKTOP_PROFILES_TEST_MARKER", marker);
            Run(local, 0, "open", "claude-code", "--id", cliId, "--cwd", work);
            VerifyProbe(marker, Path.Combine(cliRoot, "Profile", cliId), work, false);
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                string root = args[0];
                string bin = Path.Combine(root, "Mock tools");
                string work = Path.Combine(root, "Project & sample (test)");
                Directory.CreateDirectory(work);
                // This process discovers only our console probes, never an installed CLI.
                Environment.SetEnvironmentVariable("PATH", bin);
                string help = Run(root, 0, "--help");
                Check(new StringReader(help).ReadLine() == "Claude Profile Launcher" &&
                    help.Contains("claude-profile-launcher open APP"), "Missing product or command name in CLI help.");
                Check(Run(root, 0, "apps").Contains("claude-code\tClaude Code"), "Missing Claude Code.");
                Check(Run(root, 0, "--version").Trim() == typeof(CliTests).Assembly.GetName().Version.ToString(3),
                    "Incorrect version.");
                Run(root, 2, "open", "missing");
                Run(root, 2, "open", "edge", "--cwd", work);
                Run(root, 2, "open", "claude-code", "--profile");
                VerifyTerminal(root, "claude-code", "CLAUDE_CONFIG_DIR", work);
                VerifyTerminal(root, "codex", "CODEX_HOME", work);
                VerifyLegacyClaudeId(Path.Combine(root, "Legacy CLI scripts"), work);
                Console.WriteLine("Passed: terminal launch, shared Claude account commands and existing CLI profile IDs.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
