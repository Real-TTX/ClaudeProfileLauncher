using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DesktopProfiles
{
    internal static class CliProgram
    {
        private const string Help = @"Claude Profile Launcher

  claude-profile-launcher gui
  claude-profile-launcher apps
  claude-profile-launcher profiles APP
  claude-profile-launcher add APP NAME
  claude-profile-launcher open APP [--profile NAME | --id ID] [--cwd DIRECTORY]
  claude-profile-launcher --version

APP is an ID from 'apps'. Quote names or paths that contain spaces.
Use claude for Claude Desktop or claude-code for Claude Code. Both share account names.
Omit --profile and --id to open the app's default account.
For terminal tools, --cwd selects the starting folder (default: current folder).
Existing scripts can also use the desktop-profiles command.";

        [STAThread]
        private static int Main(string[] args)
        {
            return Run(args, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Console.Out, Console.Error);
        }

        internal static int Run(string[] args, string localAppData, TextWriter output, TextWriter error)
        {
            try
            {
                if (args.Length == 0 || (args.Length == 1 && (args[0] == "--help" || args[0] == "help")))
                {
                    output.WriteLine(Help);
                    return 0;
                }
                if (args.Length == 1 && args[0] == "--version")
                {
                    output.WriteLine(typeof(CliProgram).Assembly.GetName().Version.ToString(3));
                    return 0;
                }
                if (args.Length == 1 && args[0] == "gui")
                {
                    string picker = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClaudeProfileLauncher.exe");
                    if (!File.Exists(picker)) picker = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DesktopProfiles.exe");
                    if (!File.Exists(picker)) throw new FileNotFoundException("The Claude Profile Launcher app must be in the same folder as the command-line launcher.");
                    using (Process.Start(new ProcessStartInfo(picker) { UseShellExecute = false })) { }
                    return 0;
                }
                var apps = AppCatalog.List();
                if (args.Length == 1 && args[0] == "apps")
                {
                    output.WriteLine("ID\tAPP");
                    foreach (var item in apps) output.WriteLine(item.Id + "\t" + item.Name);
                    return 0;
                }
                if (args.Length < 2 || !(args[0] == "profiles" || args[0] == "add" || args[0] == "open"))
                    throw new ArgumentException("Expected gui, apps, profiles, add, or open. Run claude-profile-launcher --help for usage.");
                var app = apps.FirstOrDefault(item => String.Equals(item.Id, args[1], StringComparison.OrdinalIgnoreCase));
                if (app == null) throw new ArgumentException("Unknown app. Run claude-profile-launcher apps to list app IDs.");
                var store = ProfileStore.ForApp(localAppData, app.Id);
                switch (args[0])
                {
                    case "profiles":
                        if (args.Length != 2) throw new ArgumentException("Usage: claude-profile-launcher profiles APP");
                        output.WriteLine("ID\tACCOUNT");
                        foreach (var profile in store.Load()) output.WriteLine(profile.Id + "\t" + profile.Name);
                        return 0;
                    case "add":
                        if (args.Length != 3) throw new ArgumentException("Usage: claude-profile-launcher add APP \"Account name\"");
                        output.WriteLine(store.SaveName(null, args[2]));
                        return 0;
                    default:
                        Open(app, store.Load(), args, output);
                        return 0;
                }
            }
            catch (ArgumentException ex) { error.WriteLine(ex.Message); return 2; }
            catch (Exception ex) { error.WriteLine(ex.Message); return 1; }
        }

        private static void Open(DesktopApp app, List<AccountProfile> profiles, string[] args, TextWriter output)
        {
            string name = null, id = null, directory = null;
            for (int i = 2; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length || String.IsNullOrWhiteSpace(args[i + 1]))
                    throw new ArgumentException("Missing value for " + args[i] + ".");
                string value = args[i + 1];
                switch (args[i])
                {
                    case "--profile":
                    case "--id":
                        if (name != null || id != null) throw new ArgumentException("Select one account by name or ID.");
                        if (args[i] == "--id") id = value;
                        else name = value;
                        break;
                    case "--cwd":
                        if (directory != null || !app.IsTerminal)
                            throw new ArgumentException("--cwd can be supplied once for a terminal tool.");
                        directory = Path.GetFullPath(value);
                        if (!Directory.Exists(directory)) throw new ArgumentException("Working directory does not exist: " + directory);
                        break;
                    default: throw new ArgumentException("Unknown option: " + args[i]);
                }
            }
            AccountProfile selected;
            if (id != null)
                selected = profiles.Find(p => String.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            else if (name != null)
                selected = profiles.Find(p => String.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
            else selected = profiles.Find(p => p.IsDefault);
            if (selected == null) throw new ArgumentException("Unknown account. Run claude-profile-launcher profiles " + app.Id + ".");
            AppLauncher.Open(app, selected.DataDirectory, directory ?? Environment.CurrentDirectory);
            output.WriteLine("Opened " + app.Name + " with account \"" + selected.Name + "\".");
        }
    }
}
