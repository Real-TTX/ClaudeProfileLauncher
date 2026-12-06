using System;
using System.IO;
using System.Runtime.InteropServices;

internal static class TerminalProbe
{
    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleCP();

    private static void Main()
    {
        string destination = Environment.GetEnvironmentVariable("DESKTOP_PROFILES_TEST_MARKER");
        string key = Environment.GetEnvironmentVariable("DESKTOP_PROFILES_TEST_KEY");
        if (key != "CLAUDE_CONFIG_DIR" && key != "CODEX_HOME") throw new ArgumentException("Unexpected test key.");
        string overrideKey = key == "CLAUDE_CONFIG_DIR" ? "CLAUDE_CODE_OAUTH_TOKEN" : "OPENAI_API_KEY";
        File.WriteAllLines(destination + ".tmp", new[] {
            Environment.GetEnvironmentVariable(key), Environment.CurrentDirectory, (GetConsoleCP() != 0).ToString(),
            (Environment.GetEnvironmentVariable(overrideKey) == "desktop-profiles-test-only").ToString()
        });
        File.Move(destination + ".tmp", destination);
    }
}
