using System;
using System.IO;
using System.Linq;

namespace DesktopProfiles
{
    internal static class StoreTests
    {
        private static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }

        private static void RejectName(ProfileStore store, string name)
        {
            try { store.SaveName(null, name); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Accepted invalid or duplicate name: [" + name + "]");
        }

        private static AccountProfile ExpectSingleNamed(ProfileStore store, string id, string name)
        {
            var profiles = store.Load();
            Check(profiles.Count == 2, "Expected exactly one standard and one named profile.");
            Check(profiles[0].IsDefault && !profiles[1].IsDefault, "Standard profile must be first.");
            var profile = profiles[1];
            Check(profile.Id == id && profile.Name == name, "Profile identity or name is incorrect.");
            return profile;
        }

        private static void TestSeparateStores(string temp)
        {
            string leftRoot = Path.Combine(temp, "App A");
            string rightRoot = Path.Combine(temp, "App B");
            var left = new ProfileStore(leftRoot);
            var right = new ProfileStore(rightRoot);
            string leftId = left.SaveName(null, "Privat");
            string rightId = right.SaveName(null, "Privat");
            var first = ExpectSingleNamed(left, leftId, "Privat");
            var second = ExpectSingleNamed(right, rightId, "Privat");
            Check(Path.GetFullPath(first.DataDirectory).StartsWith(leftRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase), "App A stored profile data outside its root.");
            Check(Path.GetFullPath(second.DataDirectory).StartsWith(rightRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase), "App B stored profile data outside its root.");
            Check(!string.Equals(first.DataDirectory, second.DataDirectory, StringComparison.OrdinalIgnoreCase),
                "Two apps share a data directory.");
            Directory.CreateDirectory(first.DataDirectory);
            string marker = Path.Combine(first.DataDirectory, "test-marker.txt");
            File.WriteAllText(marker, "persist");
            Check(!File.Exists(Path.Combine(second.DataDirectory, "test-marker.txt")), "Profile data leaked across apps.");

            RejectName(left, "Privat");
            RejectName(left, " ");
            RejectName(right, "");
            Check(left.SaveName(first, "Arbeit") == leftId, "Renaming changed the ID.");
            var reopened = ExpectSingleNamed(new ProfileStore(leftRoot), leftId, "Arbeit");
            Check(reopened.DataDirectory == first.DataDirectory, "Renaming changed the data directory.");
            Check(File.ReadAllText(Path.Combine(reopened.DataDirectory, "test-marker.txt")) == "persist",
                "Profile data is unavailable after reopening.");
            ExpectSingleNamed(new ProfileStore(rightRoot), rightId, "Privat");
        }

        private static void TestAppMapping(string local)
        {
            // This layout is already on disk after running the original Claude-Konten launcher.
            string oldRoot = Path.Combine(local, "ClaudeKonten");
            string oldId = "df9ca613358447c2bc909c79f7641818";
            string oldLabels = Path.Combine(oldRoot, "Konten");
            Directory.CreateDirectory(oldLabels);
            File.WriteAllText(Path.Combine(oldLabels, oldId + ".txt"), "Privat");
            string oldData = Path.Combine(oldRoot, "Profile", oldId);
            Directory.CreateDirectory(oldData);
            var claude = ProfileStore.ForApp(local, "claude");
            var migrated = ExpectSingleNamed(claude, oldId, "Privat");
            Check(migrated.DataDirectory == oldData, "Claude did not reuse the existing data directory.");
            claude.SaveName(migrated, "Claude-Arbeit");
            Check(File.ReadAllText(Path.Combine(oldLabels, oldId + ".txt")) == "Claude-Arbeit",
                "Claude did not update its original profile list.");

            var code = ProfileStore.ForApp(local, "vscode");
            var edge = ProfileStore.ForApp(local, "edge");
            Check(code.Load().Count == 1 && edge.Load().Count == 1, "Other apps inherited Claude profiles.");
            string codeId = code.SaveName(null, "Privat");
            string edgeId = edge.SaveName(null, "Privat");
            var codeProfile = ExpectSingleNamed(ProfileStore.ForApp(local, "vscode"), codeId, "Privat");
            var edgeProfile = ExpectSingleNamed(ProfileStore.ForApp(local, "edge"), edgeId, "Privat");
            Check(codeProfile.DataDirectory != edgeProfile.DataDirectory, "App factory shared data directories.");
            ExpectSingleNamed(ProfileStore.ForApp(local, "claude"), oldId, "Claude-Arbeit");
        }

        private static string LegacyRoot(string local, string app)
        {
            return app == "claude" ? Path.Combine(local, "ClaudeKonten")
                : Path.Combine(local, "DesktopProfiles", "Daten", "claude-code");
        }

        private static string SeedLegacy(string local, string app, string id, string name)
        {
            string root = LegacyRoot(local, app);
            Directory.CreateDirectory(Path.Combine(root, "Konten"));
            File.WriteAllText(Path.Combine(root, "Konten", id + ".txt"), name);
            if (id == "standard") return null;
            string data = Directory.CreateDirectory(Path.Combine(root, "Profile", id)).FullName;
            File.WriteAllText(Path.Combine(data, "session-marker"), app + "/" + id);
            return data;
        }

        private static AccountProfile ByName(ProfileStore store, string name)
        {
            return store.Load().Single(p => String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private static void CheckViews(string local)
        {
            var desktop = ProfileStore.ForApp(local, "claude").Load();
            var cli = ProfileStore.ForApp(local, "claude-code").Load();
            Check(desktop[0].IsDefault && cli[0].IsDefault && desktop.Count(p => p.IsDefault) == 1
                && cli.Count(p => p.IsDefault) == 1, "Each view must start with its single default account.");
            Check(desktop[0].Id == "standard" && cli[0].Id == "standard" && desktop[0].CliDataDirectory == null,
                "The default account must preserve its ID and use the native CLI configuration.");
            Check(desktop.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == desktop.Count,
                "Two logical Claude accounts have the same visible name.");
            Check(desktop.Count == cli.Count, "The Claude desktop and CLI lists have different row counts.");
            foreach (var row in desktop)
            {
                var terminal = cli.Single(p => p.Name == row.Name);
                Check(row.CliDataDirectory == terminal.DataDirectory, "The GUI terminal action would open the wrong account.");
                if (!row.IsDefault)
                {
                    Check(row.DataDirectory.StartsWith(LegacyRoot(local, "claude") + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase), "The desktop account moved outside its profile root.");
                    Check(terminal.DataDirectory.StartsWith(LegacyRoot(local, "claude-code") + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase), "The CLI account moved outside its profile root.");
                }
            }
        }

        private static void TestFreshClaudeAccounts(string local)
        {
            var desktop = ProfileStore.ForApp(local, "claude");
            var cli = ProfileStore.ForApp(local, "claude-code");
            string fromDesktop = desktop.SaveName(null, "Personal");
            string fromCli = cli.SaveName(null, "Work");
            Check(ByName(desktop, "Personal").Id == fromDesktop && ByName(cli, "Work").Id == fromCli,
                "Add returned an ID that does not select the account in its originating view.");
            RejectName(cli, "personal");
            RejectName(desktop, "WORK");
            var selected = ByName(cli, "Personal");
            string oldPath = selected.DataDirectory;
            cli.SaveName(selected, "Home");
            Check(ByName(desktop, "Home").Id == fromDesktop && ByName(cli, "Home").DataDirectory == oldPath,
                "Renaming a desktop-created account from the CLI changed its identity.");
            var fromOtherView = ByName(desktop, "Work");
            desktop.SaveName(fromOtherView, "Company");
            Check(ByName(cli, "Company").Id == fromCli, "The desktop rename lost the CLI-created ID.");
            desktop.SaveName(desktop.Load()[0], "Main");
            Check(cli.Load()[0].Name == "Main", "Renaming the desktop default did not update the CLI view.");
            cli.SaveName(cli.Load()[0], "System account");
            Check(desktop.Load()[0].Name == "System account", "Renaming the CLI default did not update the desktop view.");
            RejectName(cli, "System account");
            Check(desktop.Load().Count == 3, "Expected one default and two named accounts.");
            CheckViews(local);
        }

        private static void TestLegacyClaudeAccounts(string local)
        {
            const string desktopOnly = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            const string cliOnly = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
            const string sharedDesktop = "cccccccccccccccccccccccccccccccc";
            const string sharedCli = "dddddddddddddddddddddddddddddddd";
            var desktopPath = SeedLegacy(local, "claude", desktopOnly, "Personal");
            var cliPath = SeedLegacy(local, "claude-code", cliOnly, "Consulting");
            var sharedDesktopPath = SeedLegacy(local, "claude", sharedDesktop, "Company");
            var sharedCliPath = SeedLegacy(local, "claude-code", sharedCli, "COMPANY");
            var desktop = ProfileStore.ForApp(local, "claude");
            var cli = ProfileStore.ForApp(local, "claude-code");
            CheckViews(local);
            Check(desktop.Load().Count == 4, "Expected the two same-name legacy accounts to become one logical row.");
            Check(ByName(desktop, "Personal").Id == desktopOnly && ByName(desktop, "Personal").DataDirectory == desktopPath,
                "The desktop-only legacy account lost its ID or directory.");
            Check(ByName(cli, "Consulting").Id == cliOnly && ByName(cli, "Consulting").DataDirectory == cliPath,
                "The CLI-only legacy account lost its ID or directory.");
            Check(ByName(desktop, "Company").Id == sharedDesktop && ByName(cli, "Company").Id == sharedCli,
                "Same-name legacy accounts must keep their original, different target IDs.");
            RejectName(desktop, "consulting");
            RejectName(cli, "personal");
            desktop.SaveName(ByName(desktop, "Company"), "Team");
            cli.SaveName(ByName(cli, "Team"), "Team renamed");
            CheckViews(local);
            var postDesktop = ByName(ProfileStore.ForApp(local, "claude"), "Team renamed");
            var postCli = ByName(ProfileStore.ForApp(local, "claude-code"), "Team renamed");
            Check(postDesktop.Id == sharedDesktop && postDesktop.DataDirectory == sharedDesktopPath &&
                postCli.Id == sharedCli && postCli.DataDirectory == sharedCliPath, "A paired rename moved an existing account.");
            Check(File.ReadAllText(Path.Combine(sharedDesktopPath, "session-marker")) == "claude/" + sharedDesktop &&
                File.ReadAllText(Path.Combine(sharedCliPath, "session-marker")) == "claude-code/" + sharedCli,
                "An existing session was replaced while pairing accounts.");
            Check(File.ReadAllText(Path.Combine(LegacyRoot(local, "claude"), "Konten", sharedDesktop + ".txt")) == "Team renamed",
                "The original desktop label was not updated for legacy Claude-Konten readers.");
            desktop.SaveName(null, "Company");
            Check(ByName(cli, "Company").DataDirectory != sharedCliPath && ByName(cli, "Team renamed").Id == sharedCli,
                "Reusing the old label attached a new account to the previous CLI session.");
        }

        private static void TestDefaultNameCollision(string local)
        {
            const string namedId = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
            SeedLegacy(local, "claude", "standard", "Work");
            string path = SeedLegacy(local, "claude-code", namedId, "Work");
            CheckViews(local);
            var terminal = ProfileStore.ForApp(local, "claude-code").Load();
            Check(terminal.Count == 2 && terminal[1].Id == namedId && terminal[1].DataDirectory == path,
                "A colliding default label hid the named CLI account or changed its path.");
            Check(File.ReadAllText(Path.Combine(path, "session-marker")) == "claude-code/" + namedId,
                "Resolving a default label collision changed a named session.");
        }

        private static int Main(string[] args)
        {
            try
            {
                TestSeparateStores(Path.Combine(args[0], "Stores"));
                TestAppMapping(Path.Combine(args[0], "Local App Data"));
                TestFreshClaudeAccounts(Path.Combine(args[0], "Fresh Claude"));
                TestLegacyClaudeAccounts(Path.Combine(args[0], "Legacy Claude"));
                TestDefaultNameCollision(Path.Combine(args[0], "Default collision"));
                Console.WriteLine("Passed: independent apps, shared Claude accounts, legacy identifiers and directories, renames, defaults and duplicate labels.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }
    }
}
