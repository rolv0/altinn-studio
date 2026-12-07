using System.Text.RegularExpressions;

namespace Altinn.Studio.Cli.Upgrade.v8Tov9;

/// <summary>
/// Moves the app's Dockerfile to the forms app base images (src/App/base-images) for the target framework. A stage
/// stays on Microsoft's Alpine images, at the target framework's version, when it runs something the base image
/// cannot: the build image has no apk, and the last stage's image has no shell.
/// </summary>
internal static class DockerfileMigration
{
    internal const string BuildImage = "ghcr.io/altinn/altinn-studio/forms-app-dotnet-build";
    internal const string RuntimeImage = "ghcr.io/altinn/altinn-studio/forms-app-dotnet";

    // The tag the base images carry for each .NET version: the major of the app libraries, then the .NET version.
    private static readonly Dictionary<string, string> _baseImageTags = new(StringComparer.Ordinal)
    {
        ["11.0"] = "9-11.0",
    };

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(1);

    // FROM mcr.microsoft.com/dotnet/{sdk|aspnet}:<tag>[@<digest>][ AS <stage>]
    private static readonly Regex _microsoftImage = new(
        @"^FROM\s+mcr\.microsoft\.com/dotnet/(?<image>sdk|aspnet):\S+(?<stage>\s+AS\s+\S+)?\s*$",
        RegexOptions.IgnoreCase,
        _timeout
    );

    private static readonly Regex _baseImage = new(
        @"^FROM\s+ghcr\.io/altinn/altinn-studio/forms-app-dotnet(-build)?:",
        RegexOptions.IgnoreCase,
        _timeout
    );

    // What the build stage of 51 apps in production and tt02 installs, for an npm build MSBuild runs.
    private const string ApkNpm = "RUN apk add --no-cache npm";
    private const string AptNpm =
        "RUN apt-get update && apt-get install --yes --no-install-recommends npm && rm -rf /var/lib/apt/lists/*";

    // The RUN instructions of the last stage that the base image does instead.
    private static readonly (Regex Pattern, string? Report)[] _coveredRuns =
    [
        // The user and group: the base image runs as Microsoft's user app.
        (
            new(
                @"^RUN\s+addgroup\s+-g\s+\d+\s+dotnet\s+&&\s+adduser\s+-u\s+\d+\s+-G\s+dotnet\s+-D\s+-s\s+/bin/false\s+dotnet$",
                RegexOptions.None,
                _timeout
            ),
            null
        ),
        // ICU and tzdata, which the base image has.
        (
            new(
                @"^RUN\s+(apk\s+update\s+&&\s+)?apk\s+(add|--no-cache\s+add)(\s+--no-cache)?(\s+(icu-libs|icu-data-full|tzdata))+$",
                RegexOptions.None,
                _timeout
            ),
            null
        ),
        // The folder of the Application Insights channel, which v9 does not use.
        (new(@"^RUN\s+mkdir\s+(-p\s+)?/tmp/logtelemetry$", RegexOptions.None, _timeout), null),
        (
            new(@"^RUN\s+printenv$", RegexOptions.None, _timeout),
            "Removed `RUN printenv`, which only printed the build's environment."
        ),
    ];

    // The other instructions of the last stage that the base image does instead.
    private static readonly Regex _coveredInstruction = new(
        @"^(USER\s+dotnet|ENV\s+DOTNET_SYSTEM_GLOBALIZATION_INVARIANT[=\s]\S*|ENV\s+ASPNETCORE_URLS=|ENV\s+ASPNETCORE_HTTP_PORTS=)$",
        RegexOptions.IgnoreCase,
        _timeout
    );

    // What an image without a shell cannot do in its last stage, besides an unknown RUN.
    private static readonly Regex _needsShell = new(
        @"^(HEALTHCHECK|SHELL|ONBUILD|ADD)\b|^(ENTRYPOINT|CMD)\s+[^\[\s]",
        RegexOptions.IgnoreCase,
        _timeout
    );

    private static readonly Regex _icu = new(@"\bicu-libs\b", RegexOptions.None, _timeout);

    /// <returns>
    /// Returns 0 on success, 3 for manual follow up.
    /// </returns>
    internal static async Task<int> Migrate(string projectFolder, string targetFramework)
    {
        var dockerfilePath = Path.Combine(projectFolder, "Dockerfile");
        if (!File.Exists(dockerfilePath))
        {
            UpgradeConsole.Skip("No Dockerfile found");
            return 0;
        }

        var version = targetFramework.StartsWith("net", StringComparison.OrdinalIgnoreCase)
            ? targetFramework["net".Length..]
            : targetFramework;
        var lines = await File.ReadAllLinesAsync(dockerfilePath);
        var result = _baseImageTags.TryGetValue(version, out var tag)
            ? Rewrite(lines, version, tag)
            : Rewrite(lines, version, baseImageTag: null);

        if (!result.Lines.SequenceEqual(lines))
            await File.WriteAllLinesAsync(dockerfilePath, result.Lines);

        foreach (var (status, text) in result.Messages)
            UpgradeConsole.Message(status, text);
        if (result.Messages.Count == 0)
        {
            if (!result.FoundDotnetImage)
            {
                UpgradeConsole.Todo(
                    "No .NET base image found in the Dockerfile. Update the .NET version by hand to match the app."
                );
                return 3;
            }
            UpgradeConsole.Skip("Already builds on the images for the app's .NET version");
        }
        return result.Messages.Any(message => message.Status == UpgradeMessageStatus.Todo) ? 3 : 0;
    }

    internal sealed record Result(
        List<string> Lines,
        List<(UpgradeMessageStatus Status, string Text)> Messages,
        bool FoundDotnetImage
    );

    /// <summary>
    /// Rewrites the Dockerfile's lines. Without a base image tag for the .NET version, every Microsoft image moves to
    /// that version's Alpine tag.
    /// </summary>
    internal static Result Rewrite(IReadOnlyList<string> lines, string version, string? baseImageTag)
    {
        var instructions = Instruction.Parse(lines);
        var lastFrom = instructions.FindLastIndex(instruction => instruction.Keyword == "FROM");
        var drop = new HashSet<Instruction>();
        var replace = new Dictionary<Instruction, string>();
        var messages = new List<(UpgradeMessageStatus, string)>();
        var foundDotnetImage = false;

        for (var index = 0; index < instructions.Count; index++)
        {
            var from = instructions[index];
            if (from.Keyword != "FROM")
                continue;
            var end = instructions.FindIndex(index + 1, instruction => instruction.Keyword == "FROM");
            var stage = instructions.GetRange(index + 1, (end < 0 ? instructions.Count : end) - index - 1);
            if (_baseImage.IsMatch(from.Text))
            {
                foundDotnetImage = true;
                continue;
            }
            var match = _microsoftImage.Match(from.Text);
            if (!match.Success)
                continue;
            foundDotnetImage = true;
            var stageSuffix = match.Groups["stage"].Value;
            var alpine = $"FROM mcr.microsoft.com/dotnet/{match.Groups["image"].Value}:{version}-alpine{stageSuffix}";

            var moves = baseImageTag is not null;
            if (match.Groups["image"].Value.Equals("sdk", StringComparison.OrdinalIgnoreCase))
            {
                var apk = stage.Where(instruction => instruction.Keyword == "RUN" && instruction.Text.Contains("apk "));
                var unknown = apk.Where(instruction => instruction.Text != ApkNpm).ToList();
                if (moves && unknown.Count > 0)
                {
                    moves = false;
                    messages.Add(
                        (
                            UpgradeMessageStatus.Warning,
                            $"A build stage runs `{unknown[0].Text}`, and the build image has no apk. The stage stays on Microsoft's Alpine SDK image, which Studio does not patch."
                        )
                    );
                }
                if (moves)
                {
                    replace[from] = $"FROM {BuildImage}:{baseImageTag}{stageSuffix}";
                    foreach (var npm in apk)
                    {
                        replace[npm] = AptNpm;
                        messages.Add(
                            (
                                UpgradeMessageStatus.Info,
                                "The build stage installs npm with apt-get, since the build image is Ubuntu."
                            )
                        );
                    }
                }
            }
            else if (moves && index == lastFrom)
            {
                var blocking = stage
                    .Where(instruction =>
                        instruction.Keyword == "RUN"
                            ? !_coveredRuns.Any(covered => covered.Pattern.IsMatch(instruction.Text))
                            : _needsShell.IsMatch(instruction.Text)
                    )
                    .ToList();
                if (blocking.Count > 0)
                {
                    moves = false;
                    messages.Add(
                        (
                            UpgradeMessageStatus.Todo,
                            $"The last stage runs `{blocking[0].Text}`, which the forms app base image cannot, since it has no shell or package manager. The stage stays on Microsoft's Alpine image, which Studio does not patch. Remove it, or copy the files the app needs from another stage, to move to {RuntimeImage}:{baseImageTag}."
                        )
                    );
                }
                else
                {
                    replace[from] = $"FROM {RuntimeImage}:{baseImageTag}{stageSuffix}";
                    foreach (var instruction in stage)
                    {
                        var covered = _coveredRuns.FirstOrDefault(covered => covered.Pattern.IsMatch(instruction.Text));
                        if (covered.Pattern is not null || _coveredInstruction.IsMatch(instruction.Text))
                        {
                            drop.Add(instruction);
                            if (covered.Report is not null)
                                messages.Add((UpgradeMessageStatus.Info, covered.Report));
                        }
                    }
                    if (!stage.Any(instruction => instruction.Keyword == "RUN" && _icu.IsMatch(instruction.Text)))
                        messages.Add(
                            (
                                UpgradeMessageStatus.Info,
                                "The app had no ICU, and now gets it: it formats dates and numbers for cultures such as nb-NO, rather than as the invariant culture."
                            )
                        );
                }
            }
            else if (moves)
            {
                moves = false;
            }

            if (!moves && from.Text != alpine)
                replace[from] = alpine;
        }

        if (replace.Count == 0 && drop.Count == 0)
            return new Result([.. lines], messages, foundDotnetImage);

        var output = new List<string>();
        var dropped = new HashSet<int>();
        foreach (var instruction in drop)
        {
            for (var line = instruction.Start; line <= instruction.End; line++)
                dropped.Add(line);
            // The comment directly above a dropped instruction is about it.
            for (var line = instruction.Start - 1; line >= 0 && lines[line].TrimStart().StartsWith('#'); line--)
                dropped.Add(line);
        }
        var replacements = new Dictionary<int, string>();
        foreach (var (instruction, text) in replace)
        {
            replacements[instruction.Start] = text;
            for (var line = instruction.Start + 1; line <= instruction.End; line++)
                dropped.Add(line);
        }
        for (var line = 0; line < lines.Count; line++)
        {
            if (replacements.TryGetValue(line, out var replacement))
            {
                output.Add(replacement);
                continue;
            }
            if (dropped.Contains(line))
                continue;
            // One blank line where removed lines leave several.
            if (string.IsNullOrWhiteSpace(lines[line]) && output.Count > 0 && string.IsNullOrWhiteSpace(output[^1]))
                continue;
            output.Add(lines[line]);
        }
        var summary = replace
            .Keys.Where(instruction => instruction.Keyword == "FROM")
            .Select(instruction => replace[instruction]);
        if (summary.Any(from => from.Contains("ghcr.io/", StringComparison.Ordinal)))
            messages.Insert(0, (UpgradeMessageStatus.Ok, $"Builds on the forms app base images, {baseImageTag}"));
        else
            messages.Insert(0, (UpgradeMessageStatus.Ok, $"Updated to .NET image tag '{version}-alpine'"));
        return new Result(output, messages, foundDotnetImage);
    }

    /// <summary>A Dockerfile instruction, from its first to its last line, with its continuations joined.</summary>
    private sealed class Instruction(int start, int end, string text)
    {
        public int Start { get; } = start;
        public int End { get; } = end;
        public string Text { get; } = text;
        public string Keyword { get; } = text.Split(' ', 2)[0].ToUpperInvariant();

        public static List<Instruction> Parse(IReadOnlyList<string> lines)
        {
            var instructions = new List<Instruction>();
            var start = 0;
            while (start < lines.Count)
            {
                var text = lines[start].Trim();
                if (text.Length == 0 || text.StartsWith('#'))
                {
                    start++;
                    continue;
                }
                var end = start;
                while (text.EndsWith('\\') && end + 1 < lines.Count)
                {
                    end++;
                    var next = lines[end].Trim();
                    if (!next.StartsWith('#'))
                        text = text[..^1].TrimEnd() + " " + next;
                }
                instructions.Add(
                    new Instruction(start, end, Regex.Replace(text, @"\s+", " ", RegexOptions.None, _timeout))
                );
                start = end + 1;
            }
            return instructions;
        }
    }
}
