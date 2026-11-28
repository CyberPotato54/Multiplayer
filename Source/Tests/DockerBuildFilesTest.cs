namespace Tests;

// The image build files. Final sweep M-1: the compose build passes the commit hash and keeps the live data directory
// out of the build context. SEC2 M3: the base images are pinned by digest. The public release lane: the build id
// check, the setuid strip and the image labels. The arm64 lane: the SDK stage cross-compiles for the target platform.
[TestFixture]
public class DockerBuildFilesTest
{
    private static string Read(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Source", "Server", "Dockerfile")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);
        return File.ReadAllText(Path.Combine(new[] { dir! }.Concat(parts).ToArray())).Replace("\r\n", "\n");
    }

    [Test]
    public void Compose_PassesTheCommitHash()
    {
        var compose = Read("Source", "Server", "docker-compose.yml");

        Assert.That(compose, Does.Contain("\n      args:\n        MP_GIT_HASH: ${MP_GIT_HASH:-}\n"));
    }

    // A Windows checkout with autocrlf gives release-build.txt a CR, which $(cat ...) keeps and the Dockerfile's build
    // id check refuses. The compose comment strips it, as docs/hosting.md does (n1 docs audit, finding 11).
    [Test]
    public void Compose_TellsHowToReadTheBuildId_WithoutALineEnd()
    {
        var compose = Read("Source", "Server", "docker-compose.yml");

        Assert.That(compose, Does.Contain(
            "#   MP_GIT_HASH=$(tr -d '\\r\\n' < ../../deploy/release-build.txt) docker compose build\n"));
        Assert.That(compose, Does.Not.Contain("$(cat "));
    }

    [Test]
    public void Dockerfile_RefusesABuildWithoutTheHash()
    {
        var dockerfile = Read("Source", "Server", "Dockerfile");

        Assert.That(dockerfile, Does.Contain("RUN test -n \"$MP_GIT_HASH\" ||"));
        Assert.That(dockerfile.IndexOf("RUN test -n \"$MP_GIT_HASH\"", StringComparison.Ordinal),
            Is.LessThan(dockerfile.IndexOf("RUN dotnet build", StringComparison.Ordinal)));
    }

    [Test]
    public void BuildContext_LeavesOutTheComposeDataDirectory()
    {
        // The compose context is Source/ and its volume ./data is Source/Server/data.
        var compose = Read("Source", "Server", "docker-compose.yml");
        Assert.That(compose, Does.Contain("\n      context: ..\n"));
        Assert.That(compose, Does.Contain("\n      - ./data:/data\n"));

        var lines = Read("Source", ".dockerignore").TrimStart('﻿').Split('\n').Select(l => l.Trim());
        Assert.That(lines, Does.Contain("Server/data"));
    }

    // The public release lane's build id check: the id becomes part of the version string, so the build refuses any
    // value other than 7 lowercase hex characters before it builds. tools/test/release-files-test.sh runs the check in sh.
    [Test]
    public void Dockerfile_TakesOnlyASevenCharacterLowercaseHexBuildId()
    {
        var dockerfile = Read("Source", "Server", "Dockerfile");
        const string caseLine = "RUN case \"$MP_GIT_HASH\" in ";
        var at = dockerfile.IndexOf(caseLine, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "no build id check in the Dockerfile");

        var check = dockerfile.Substring(at, dockerfile.IndexOf("esac", at, StringComparison.Ordinal) + 4 - at);
        var pattern = check.Substring(caseLine.Length, check.IndexOf(')') - caseLine.Length);
        Assert.That(pattern, Is.EqualTo(string.Concat(Enumerable.Repeat("[0-9a-f]", 7))));
        Assert.That(check, Does.Match(@"\*\) echo ""[^""]+"" >&2; exit 1 ;;"));

        // A sh glob matches the whole value: \A and \z, because $ would also match before a trailing newline.
        var accepts = new System.Text.RegularExpressions.Regex(@"\A" + pattern + @"\z");
        foreach (var id in new[] { "135baeb", "c1c1c1c" })
            Assert.That(accepts.IsMatch(id), Is.True, id);
        foreach (var id in new[] { "", "xyz", "135BAEB", "135baeb4", "135bae", "135 baeb", "135baeg", "135baeb\n" })
            Assert.That(accepts.IsMatch(id), Is.False, id);

        Assert.That(at, Is.LessThan(dockerfile.IndexOf("RUN dotnet build", StringComparison.Ordinal)));
        Assert.That(at, Is.LessThan(dockerfile.IndexOf("ENV MP_GIT_HASH=$MP_GIT_HASH", StringComparison.Ordinal)));
    }

    [Test]
    public void FinalStage_StripsSetuidAndSetgidBits_AfterItsFilesArrive()
    {
        var final = FinalStage();
        const string strip = "RUN find / -xdev -perm /6000 -type f -exec chmod a-s {} +";

        Assert.That(final, Does.Contain(strip));
        var stripAt = final.IndexOf(strip, StringComparison.Ordinal);
        var copyAt = final.IndexOf("COPY --from=publish", StringComparison.Ordinal);
        var userAt = final.IndexOf("RUN useradd", StringComparison.Ordinal);
        Assert.That(copyAt, Is.GreaterThanOrEqualTo(0), "the final stage has no COPY --from=publish");
        Assert.That(userAt, Is.GreaterThanOrEqualTo(0), "the final stage has no RUN useradd");
        Assert.That(stripAt, Is.GreaterThan(copyAt));
        Assert.That(stripAt, Is.GreaterThan(userAt));
        // The one later RUN writes the mpctl script, which has no setuid bit. The count takes every RUN word, so an
        // ONBUILD RUN or a RUN inside a continued line counts too.
        var rest = final.Substring(stripAt + strip.Length);
        Assert.That(System.Text.RegularExpressions.Regex.Matches(rest, @"\bRUN\b").Count, Is.EqualTo(1));
        var later = rest.Split('\n').Single(l => l.StartsWith("RUN ", StringComparison.Ordinal));
        Assert.That(later, Does.StartWith("RUN printf ").And.EndWith("chmod 755 /usr/local/bin/mpctl"));
    }

    [Test]
    public void FinalStage_LabelsTheImageWithTheForksSourceAndLicense()
    {
        var final = FinalStage();

        Assert.That(final, Does.Contain("LABEL org.opencontainers.image.source=\"https://github.com/CyberPotato54/Multiplayer\" \\\n"));
        Assert.That(final, Does.Contain("      org.opencontainers.image.licenses=\"MIT\" \\\n"));
        Assert.That(final, Does.Contain("      org.opencontainers.image.title=\""));
        Assert.That(final, Does.Contain("      org.opencontainers.image.description=\""));
        // The base image's version label is Ubuntu's; the empty value replaces it, the image tag carries the version.
        Assert.That(final, Does.Contain("      org.opencontainers.image.version=\"\"\n"));
    }

    private static string FinalStage()
    {
        var dockerfile = Read("Source", "Server", "Dockerfile");
        var at = dockerfile.IndexOf("\nFROM base AS final\n", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "no final stage");
        Assert.That(dockerfile.IndexOf("\nFROM ", at + 1, StringComparison.Ordinal), Is.EqualTo(-1),
            "the final stage is not the last one");
        return dockerfile.Substring(at + 1);
    }

    [Test]
    public void BaseImages_ArePinnedByDigest()
    {
        var froms = Read("Source", "Server", "Dockerfile").TrimStart('﻿').Split('\n')
            .Where(l => l.StartsWith("FROM ", StringComparison.Ordinal) && l.Contains(" mcr.", StringComparison.Ordinal))
            .ToList();

        // The runtime stage runs on the target platform. The SDK stage runs on the build machine's platform (the arm64
        // lane), so its line carries --platform=$BUILDPLATFORM before the pinned image.
        Assert.That(froms, Has.Count.EqualTo(2));
        Assert.That(froms[0], Does.Match(@"^FROM mcr\.microsoft\.com/dotnet/runtime:10\.0@sha256:[0-9a-f]{64} AS base$"));
        Assert.That(froms[1],
            Does.Match(@"^FROM --platform=\$BUILDPLATFORM mcr\.microsoft\.com/dotnet/sdk:10\.0@sha256:[0-9a-f]{64} AS build$"));
    }

    // The arm64 lane: one Dockerfile builds linux/amd64 and linux/arm64. The SDK compiles for the target with -a, the
    // build refuses any other architecture, and only the SDK stage leaves the target platform. The suite cannot ask a
    // registry whether a digest is a multi-platform index, so it pins the comment that says the pins must be one.
    [Test]
    public void BuildStages_CompileForTheTargetArchitecture()
    {
        var dockerfile = Read("Source", "Server", "Dockerfile");
        var lines = dockerfile.Split('\n');

        Assert.That(dockerfile, Does.Contain("# Each digest is the multi-platform index (a manifest list that includes linux/amd64, linux/arm64"));

        var platformFroms = lines.Where(l => l.StartsWith("FROM ", StringComparison.Ordinal) && l.Contains("--platform")).ToList();
        Assert.That(platformFroms, Has.Count.EqualTo(1));
        Assert.That(platformFroms[0], Does.StartWith("FROM --platform=$BUILDPLATFORM ").And.EndWith(" AS build"));

        var build = Stage(dockerfile, "build");
        var publish = Stage(dockerfile, "publish");

        // ARG TARGETARCH, then the guard, before the first dotnet call of the build stage.
        var argAt = build.IndexOf("\nARG TARGETARCH\n", StringComparison.Ordinal);
        const string guard = "RUN case \"$TARGETARCH\" in amd64|arm64) ;; \\\n";
        var guardAt = build.IndexOf(guard, StringComparison.Ordinal);
        var restoreAt = build.IndexOf("RUN dotnet restore", StringComparison.Ordinal);
        Assert.That(argAt, Is.GreaterThanOrEqualTo(0), "the build stage does not declare ARG TARGETARCH");
        Assert.That(guardAt, Is.GreaterThan(argAt), "no architecture guard after ARG TARGETARCH");
        Assert.That(restoreAt, Is.GreaterThan(guardAt), "the guard does not come before dotnet restore");
        var guardBlock = build.Substring(guardAt, build.IndexOf("esac", guardAt, StringComparison.Ordinal) + 4 - guardAt);
        Assert.That(guardBlock, Does.Match(@"\*\) echo ""[^""]+"" >&2; exit 1 ;;"));

        // An ARG ends with its stage, so the publish stage declares it again before it publishes.
        var publishArgAt = publish.IndexOf("\nARG TARGETARCH\n", StringComparison.Ordinal);
        Assert.That(publishArgAt, Is.GreaterThanOrEqualTo(0), "the publish stage does not declare ARG TARGETARCH");
        Assert.That(publish.IndexOf("RUN dotnet publish", StringComparison.Ordinal), Is.GreaterThan(publishArgAt));

        var dotnetRuns = lines.Where(l => l.StartsWith("RUN dotnet ", StringComparison.Ordinal)).ToList();
        Assert.That(dotnetRuns.Select(l => l.Split(' ')[2]), Is.EqualTo(new[] { "restore", "build", "publish" }));
        foreach (var run in dotnetRuns)
            Assert.That(run, Does.EndWith(" -a \"$TARGETARCH\""), run);
    }

    // The text of one stage, from its FROM line to the next FROM line.
    private static string Stage(string dockerfile, string name)
    {
        var header = System.Text.RegularExpressions.Regex.Match(dockerfile, @"(?m)^FROM [^\n]* AS " + name + "\n");
        Assert.That(header.Success, Is.True, "no stage " + name);
        var next = dockerfile.IndexOf("\nFROM ", header.Index + 1, StringComparison.Ordinal);
        return next < 0 ? dockerfile.Substring(header.Index) : dockerfile.Substring(header.Index, next + 1 - header.Index);
    }
}
