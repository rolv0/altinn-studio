# Forms app base images

The images a forms app's Dockerfile builds on from v9 of the app libraries: `forms-app-dotnet-build` for the build stage
and `forms-app-dotnet` for the last stage. Studio owns them, so what a new build of an app gets changes without a change
in the app's source. That includes .NET's patches, globalization and time zone data, and the user the app runs as.

## What they are

- `forms-app-dotnet` wraps Microsoft's Chiseled ASP.NET Core image with ICU and tzdata, as
  [decision-log#42](https://github.com/Altinn/altinn-decision-log/issues/42) decides. It has no shell and no package
  manager, so an app's last stage copies files and runs nothing. It runs as Microsoft's user `app`, uid 1654, which the
  [app chart](../../../charts/app/README.md) names for an app on runtime version 9.
- `forms-app-dotnet-build` wraps Microsoft's .NET SDK image on the same Ubuntu release.

Each Dockerfile says what it adds to Microsoft's image. What only one app needs belongs in that app's Dockerfile.

## Tags

Apps name the tag `9-11.0`: the major of the app libraries the images are for, then the .NET version they carry. Every
publish moves it, so an app gets a patched base when Studio builds it again, at its next release. A deployed app keeps
the base it was built on. A later .NET version gets a tag of its own, such as `9-12.0`.

Each publish also gets an immutable tag with Microsoft's .NET version and the commit, such as `9-11.0.0-7ffe7a958a`. The
last stage's label `studio.altinn.forms-app.base-image` names it, and every app image inherits the label. An app's image
therefore says which base it was built on, and an app on an old base shows up by comparing its label with the current
`9-11.0`.

## Patches

The Dockerfiles name Microsoft's images by digest. Microsoft moves its tags for .NET's patches, and when it rebuilds for
Ubuntu's fixes. Renovate then opens a pull request, and one of squad kjøring approves and merges it:

- The pull request's check has built both images on both architectures and passed the smoke test. That builds the v9
  app template on the new images and starts it with the app chart's security settings for runtime version 9, and checks
  the globalization and time zone data.
- The check's log shows the immutable tags, which carry the .NET version. A new .NET version has release notes from
  Microsoft, which say what changed.

[app-base-images.yaml](../../../.github/workflows/app-base-images.yaml) publishes the images when the pull request
merges, and moves `9-11.0`.

## Taking a bad image back

Run the workflow by hand with the commit whose images were good. It moves `9-11.0` of both images back to them. Then
revert the commit that published the bad ones, so that the next publish does not bring them back. An app built on a
bad image gets the good one at its next release.

## Build and test

[build.mjs](build.mjs) builds both images for this machine's architecture, and [test/smoke.mjs](test/smoke.mjs) runs
the smoke test on them, as the workflow does on each architecture. Both run with Node and Docker or Podman, which
`CONTAINER` names, on any platform.
