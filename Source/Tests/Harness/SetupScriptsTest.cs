using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// <summary>Keeps the text that tools/harness/prepare-game.ps1 holds equal to the harness code it copies.</summary>
[TestFixture]
public class SetupScriptsTest
{
    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        if (dir == null)
            throw new InvalidOperationException("no folder above the test directory holds Source/Multiplayer.sln");
        return dir.FullName;
    }

    [Test]
    public void PrepareGame_HoldsTheHarnessTomlTemplate()
    {
        var path = Path.Combine(FindRepositoryRoot(), "tools", "harness", "prepare-game.ps1");
        var lines = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n');

        var start = Array.IndexOf(lines, "$harnessTomlTemplate = @'");
        start.Should().BeGreaterThanOrEqualTo(0, "the script holds the template here-string");
        var end = Array.IndexOf(lines, "'@", start + 1);
        end.Should().BeGreaterThan(start, "the here-string ends on a line of its own");

        var held = string.Join("\n", lines[(start + 1)..end]);
        var expected = HarnessConfig.Template.Replace("\r\n", "\n").TrimEnd('\n');
        held.Should().Be(expected);
    }

    [Test]
    public void BuildScript_ThrottleDoesNotPipeTasklistIntoGrepQ()
    {
        // grep -q closes the pipe at its first match, tasklist.exe then exits 141 and pipefail makes the test false.
        var path = Path.Combine(FindRepositoryRoot(), "tools", "harness", "build.sh");
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        text.Should().NotContain("tasklist.exe | grep", "the throttle test must not depend on a pipe under pipefail");
        text.Should().Contain("tasks=\"$(tasklist.exe 2>/dev/null)\" || tasks=\"\"");
        text.Should().Contain("grep -qiE \"$throttle\" <<< \"$tasks\"");
    }

    // The machine's own values live in the git-ignored tools/harness/local.conf, so the scripts carry generic defaults.
    [Test]
    public void BuildScript_TakesItsMachineValuesFromTheLocalFile()
    {
        var root = FindRepositoryRoot();
        var text = File.ReadAllText(Path.Combine(root, "tools", "harness", "build.sh")).Replace("\r\n", "\n");

        text.Should().Contain("local_file=\"${MP_HARNESS_LOCAL:-$here/local.conf}\"");
        text.Should().Contain("throttle=\"${BUILD_THROTTLE_PATTERN:-${local_throttle:-RimWorldWin64}}\"");
        text.Should().Contain("elif [ -n \"${MP_HARNESS_ROOT:-}\" ]; then root=\"$MP_HARNESS_ROOT\"; root_from=\"MP_HARNESS_ROOT\"");
        text.Should().Contain("[[ \"$root\" == /* ]] || fail");
        text.IndexOf("echo \"root=$root (from $root_from)\"", StringComparison.Ordinal).Should()
            .BeLessThan(text.IndexOf("git clone -q", StringComparison.Ordinal), "a build names its root before the clone");
        text.Should().Contain("clone=\"$(wsl_path \"${local_clone:-~/.cache/rwmp-harness/clone}\")\"");
        text.Should().NotContain("/mnt/", "the root comes from --root, the local file or the user's profile folder");
    }

    [Test]
    public void PrepareGame_TakesItsMachineValuesFromTheLocalFileAndHarnessToml()
    {
        var root = FindRepositoryRoot();
        var text = File.ReadAllText(Path.Combine(root, "tools", "harness", "prepare-game.ps1")).Replace("\r\n", "\n");

        text.Should().Contain("Join-Path $PSScriptRoot 'local.conf'");
        text.Should().Contain("$Steam = Read-SteamGame (Join-Path $rootFull 'harness.toml')");
        text.Should().Contain($"$defaultSteam = '{HarnessConfig.DefaultSteamGame}'");
        text.Should().Contain("[string]$Root,\n").And.Contain("[string]$Steam,\n");
        File.ReadAllText(Path.Combine(root, ".gitignore")).Replace("\r\n", "\n").Split('\n')
            .Should().Contain("/tools/harness/local.conf");
    }
}
