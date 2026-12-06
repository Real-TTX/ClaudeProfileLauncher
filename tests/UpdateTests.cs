using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopProfiles
{
    internal static class UpdateTests
    {
        private static readonly byte[] Payload = Encoding.UTF8.GetBytes("Claude Profile Launcher update fixture");
        private static readonly Version Installed = new Version(1, 4, 0, 0);

        private static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }

        private static UpdateRelease Release(string tag, bool draft, bool prerelease, long size, string digest,
            string repository = "Real-TTX/ClaudeProfileLauncher", string asset = "ClaudeProfileLauncher-Setup.exe",
            bool includeLegacyAlias = false)
        {
            string json = "{\"tag_name\":\"" + tag + "\",\"draft\":" + (draft ? "true" : "false")
                + ",\"prerelease\":" + (prerelease ? "true" : "false")
                + ",\"assets\":[{\"name\":\"" + asset + "\",\"state\":\"uploaded\",\"size\":" + size
                + ",\"digest\":\"sha256:" + digest + "\",\"browser_download_url\":"
                + "\"https://github.com/" + repository + "/releases/download/" + tag + "/" + asset + "\"}"
                + (includeLegacyAlias ? ",{\"name\":\"DesktopProfiles-Setup.exe\"}" : "") + "]}";
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return UpdateService.ParseRelease(stream, Installed);
        }

        private static void RejectAsset(string repository, string name, string hash)
        {
            try { Release("v2.0.0", false, false, Payload.Length, hash, repository, name); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Accepted a setup outside the canonical release: " + repository + "/" + name);
        }

        private static void TestRedirects()
        {
            Check(UpdateService.IsAssetRedirectAllowed(new Uri("https://release-assets.githubusercontent.com/asset?sig=example")),
                "The GitHub release CDN redirect was rejected.");
            foreach (string target in new[] {
                "http://release-assets.githubusercontent.com/asset",
                "https://release-assets.githubusercontent.com.example.org/asset",
                "https://release-assets.githubusercontent.com:8443/asset",
                "https://user@release-assets.githubusercontent.com/asset",
                "https://release-assets.githubusercontent.com/asset#fragment"
            })
                Check(!UpdateService.IsAssetRedirectAllowed(new Uri(target)), "Unexpected redirect allowed: " + target);
        }

        private static async Task ExpectDownloadFailure(UpdateRelease release, string directory, CancellationToken token)
        {
            var before = Directory.GetFileSystemEntries(directory).OrderBy(path => path).ToArray();
            Exception failure = null;
            using (var stream = new MemoryStream(Payload))
            {
                try { await UpdateService.SaveVerifiedAsync(release, stream, directory, null, token); }
                catch (Exception ex) { failure = ex; }
            }
            if (token.IsCancellationRequested)
                Check(failure is OperationCanceledException, "Expected download cancellation.");
            else
                Check(failure is IOException || failure is InvalidDataException || failure is CryptographicException,
                    "Expected the invalid payload to be rejected, got: " + failure);
            Check(before.SequenceEqual(Directory.GetFileSystemEntries(directory).OrderBy(path => path)),
                "A failed download left files behind or deleted another attempt.");
        }

        private static async Task Verify(string scratch)
        {
            string hash;
            using (SHA256 sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(Payload)).Replace("-", "").ToLowerInvariant();
            UpdateRelease newer = Release("v1.10.0", false, false, Payload.Length, hash);
            Check(newer != null, "Numeric version comparison must rank 1.10 above 1.4.");
            Check(Release("v1.4.0", false, false, Payload.Length, hash) == null, "Equal versions must be ignored.");
            Check(Release("v1.1.9", false, false, Payload.Length, hash) == null, "Older versions must be ignored.");
            Check(Release("v2.0.0", false, true, Payload.Length, hash) == null, "Prereleases must be ignored.");
            Check(Release("v2.0.0", true, false, Payload.Length, hash) == null, "Draft releases must be ignored.");
            Check(Release("v2.0.0-rc.1", false, false, Payload.Length, hash) == null, "Prerelease tags must be ignored.");
            RejectAsset("Real-TTX/DesktopProfiles", "ClaudeProfileLauncher-Setup.exe", hash);
            RejectAsset("Real-TTX/ClaudeProfileLauncher", "DesktopProfiles-Setup.exe", hash);
            RejectAsset("Real-TTX/DesktopProfiles", "DesktopProfiles-Setup.exe", hash);
            Check(Release("v1.5.0", false, false, Payload.Length, hash, includeLegacyAlias: true) != null,
                "A release carrying a legacy compatibility asset must still select the canonical installer.");
            TestRedirects();

            string directory = Directory.CreateDirectory(Path.Combine(scratch, "Update downloads")).FullName;
            string verified;
            using (var stream = new MemoryStream(Payload))
                verified = await UpdateService.SaveVerifiedAsync(newer, stream, directory, null, CancellationToken.None);
            Check(Path.GetFileName(verified) == "ClaudeProfileLauncher-Setup.exe", "Unexpected verified setup filename.");
            Check(File.ReadAllBytes(verified).SequenceEqual(Payload), "The verified file differs from its input.");
            await ExpectDownloadFailure(Release("v1.10.0", false, false, Payload.Length, new string('0', 64)),
                directory, CancellationToken.None);
            await ExpectDownloadFailure(Release("v1.10.0", false, false, Payload.Length + 1, hash),
                directory, CancellationToken.None);
            await ExpectDownloadFailure(Release("v1.10.0", false, false, Payload.Length - 1, hash),
                directory, CancellationToken.None);
            await ExpectDownloadFailure(newer, directory, new CancellationToken(true));
            Check(File.ReadAllBytes(verified).SequenceEqual(Payload), "A failed attempt damaged a verified update.");
        }

        private static int Main(string[] args)
        {
            Verify(args[0]).GetAwaiter().GetResult();
            Console.WriteLine("Passed: stable version comparison, trusted redirects, verified download, corrupt or incomplete data, cancellation and cleanup.");
            return 0;
        }
    }
}
