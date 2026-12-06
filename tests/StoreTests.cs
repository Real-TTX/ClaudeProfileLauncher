using System;
using System.IO;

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

        private static int Main(string[] args)
        {
            try
            {
                TestSeparateStores(Path.Combine(args[0], "Stores"));
                TestAppMapping(Path.Combine(args[0], "Local App Data"));
                Console.WriteLine("Passed: independent profiles, persistence, duplicate and empty names, legacy Claude path, app mapping.");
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
