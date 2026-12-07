using Altinn.Studio.Cli.Upgrade;
using Altinn.Studio.Cli.Upgrade.v8Tov9;

namespace Studioctl.Tests.Upgrade.v8Tov9;

/// <summary>
/// The upgrade moves an app's Dockerfile to the forms app base images, and leaves a stage on Microsoft's Alpine image
/// when it runs what the base image cannot. The cases are those of the apps in production and tt02.
/// </summary>
public sealed class DockerfileMigrationTests
{
    private static DockerfileMigration.Result Rewrite(string dockerfile) =>
        DockerfileMigration.Rewrite(dockerfile.Split('\n'), "11.0", "9-11.0");

    private static string Text(DockerfileMigration.Result result) => string.Join('\n', result.Lines);

    private static string TemplateDockerfile(string template) =>
        File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "Upgrade", "v8Tov9", "TestData", template + ".Dockerfile")
            )
            .ReplaceLineEndings("\n");

    [Fact]
    public void TheV8TemplatesDockerfileBecomesTheV9Templates()
    {
        var result = Rewrite(TemplateDockerfile("v8"));

        Assert.Equal(TemplateDockerfile("v9").TrimEnd('\n'), Text(result).TrimEnd('\n'));
        Assert.DoesNotContain(result.Messages, message => message.Status == UpgradeMessageStatus.Todo);
    }

    [Fact]
    public void AnAppKeepsWhatItOwns()
    {
        var result = Rewrite(
            """
            FROM mcr.microsoft.com/dotnet/sdk:8.0-alpine@sha256:b3b30660074659c3f41373d7a3d6f2512b79453b017c0754693215eb64854745 AS build
            WORKDIR /
            COPY /App ./App
            RUN dotnet build App.csproj -c Release -o /app_output

            FROM node:lts-alpine3.21 AS frontend_build
            RUN npm ci

            FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine@sha256:f7c13dc6c0bfc8f988a3677b739296c95794557ddd0e62e315eae8fc3aa505c1 AS final
             # Add globalization timezone support
            RUN apk add --no-cache icu-data-full icu-libs tzdata
            ENV TZ=Europe/Oslo
            WORKDIR /app
            COPY --from=build /app_output .
            COPY --from=frontend_build /frontend/dist /app/wwwroot
            RUN addgroup -g 3000 dotnet && adduser -u 0848 -G dotnet -D -s /bin/false dotnet
            USER dotnet
            RUN printenv
            ENTRYPOINT ["dotnet", "Altinn.App.dll"]
            """
        );

        Assert.Equal(
            """
            FROM ghcr.io/altinn/altinn-studio/forms-app-dotnet-build:9-11.0 AS build
            WORKDIR /
            COPY /App ./App
            RUN dotnet build App.csproj -c Release -o /app_output

            FROM node:lts-alpine3.21 AS frontend_build
            RUN npm ci

            FROM ghcr.io/altinn/altinn-studio/forms-app-dotnet:9-11.0 AS final
            ENV TZ=Europe/Oslo
            WORKDIR /app
            COPY --from=build /app_output .
            COPY --from=frontend_build /frontend/dist /app/wwwroot
            ENTRYPOINT ["dotnet", "Altinn.App.dll"]
            """,
            Text(result)
        );
        Assert.Contains(result.Messages, message => message.Text.Contains("printenv", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Messages, message => message.Status == UpgradeMessageStatus.Todo);
    }

    [Fact]
    public void ABuildStageThatInstallsNpmGetsItFromApt()
    {
        var result = Rewrite(
            """
            FROM mcr.microsoft.com/dotnet/sdk:8.0-alpine AS build
            WORKDIR /App
            RUN apk add --no-cache npm
            RUN dotnet publish App.csproj --configuration Release --output /app_output

            FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine AS final
            COPY --from=build /app_output .
            ENTRYPOINT ["dotnet", "Altinn.Application.dll"]
            """
        );

        Assert.Contains(
            "\nRUN apt-get update && apt-get install --yes --no-install-recommends npm && rm -rf /var/lib/apt/lists/*\n",
            Text(result),
            StringComparison.Ordinal
        );
        Assert.StartsWith("FROM ghcr.io/altinn/altinn-studio/forms-app-dotnet-build:9-11.0 AS build", Text(result));
        // Without ICU before, the app formats with real cultures now, which the report says.
        Assert.Contains(result.Messages, message => message.Text.Contains("no ICU", StringComparison.Ordinal));
    }

    [Fact]
    public void ABuildStageWithOtherPackagesStaysOnAlpine()
    {
        var result = Rewrite(
            """
            FROM mcr.microsoft.com/dotnet/sdk:8.0-alpine AS build
            RUN apk add --no-cache npm python3
            RUN dotnet publish App.csproj --configuration Release --output /app_output

            FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine AS final
            COPY --from=build /app_output .
            ENTRYPOINT ["dotnet", "Altinn.Application.dll"]
            """
        );

        Assert.StartsWith(
            "FROM mcr.microsoft.com/dotnet/sdk:11.0-alpine AS build\nRUN apk add --no-cache npm python3",
            Text(result)
        );
        Assert.Contains("FROM ghcr.io/altinn/altinn-studio/forms-app-dotnet:9-11.0 AS final", Text(result));
        Assert.Contains(
            result.Messages,
            message =>
                message.Status == UpgradeMessageStatus.Warning
                && message.Text.Contains("python3", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("RUN apk add --no-cache socat")]
    [InlineData("RUN apk add --no-cache fontconfig ttf-liberation ttf-dejavu && fc-cache -fv")]
    [InlineData("HEALTHCHECK CMD wget -q --spider http://localhost:5005/health || exit 1")]
    [InlineData("ENTRYPOINT dotnet Altinn.Application.dll")]
    public void ALastStageThatNeedsAShellStaysOnAlpine(string instruction)
    {
        var dockerfile = $"""
            FROM mcr.microsoft.com/dotnet/sdk:8.0-alpine AS build
            RUN dotnet publish App.csproj --configuration Release --output /app_output

            FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine AS final
            COPY --from=build /app_output .
            USER dotnet
            {instruction}
            """;

        var result = Rewrite(dockerfile);

        Assert.Equal(
            dockerfile
                .Replace("sdk:8.0-alpine", "forms-app-dotnet-build:9-11.0", StringComparison.Ordinal)
                .Replace(
                    "mcr.microsoft.com/dotnet/forms-app",
                    "ghcr.io/altinn/altinn-studio/forms-app",
                    StringComparison.Ordinal
                )
                .Replace("aspnet:8.0-alpine", "aspnet:11.0-alpine", StringComparison.Ordinal),
            Text(result)
        );
        var todo = Assert.Single(result.Messages, message => message.Status == UpgradeMessageStatus.Todo);
        Assert.Contains(instruction, todo.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ADockerfileOnTheBaseImagesStaysAsItIs()
    {
        var dockerfile = TemplateDockerfile("v9");

        var result = Rewrite(dockerfile);

        Assert.Equal(dockerfile.Split('\n'), result.Lines);
        Assert.Empty(result.Messages);
        Assert.True(result.FoundDotnetImage);
    }

    [Fact]
    public void ANetVersionWithoutBaseImagesMovesToMicrosoftsAlpineImages()
    {
        var result = DockerfileMigration.Rewrite(TemplateDockerfile("v8").Split('\n'), "12.0", baseImageTag: null);

        Assert.Contains("FROM mcr.microsoft.com/dotnet/sdk:12.0-alpine AS build", result.Lines);
        Assert.Contains("FROM mcr.microsoft.com/dotnet/aspnet:12.0-alpine AS final", result.Lines);
        Assert.Contains("USER dotnet", result.Lines);
    }
}
