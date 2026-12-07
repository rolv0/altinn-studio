# Forms app base images

The images a v9 app's Dockerfile builds on: `forms-app-dotnet-build` for the build stage and `forms-app-dotnet` for the
last. Studio owns them, so a fix to .NET, its time zone and globalization data or the user an app runs as reaches every
app at its next release, without a change in the app's source.

- They wrap Microsoft's Ubuntu Chiseled images ([decision-log#42](https://github.com/Altinn/altinn-decision-log/issues/42)).
  The last stage's image has no shell, so an app's last stage only copies files.
- The [app chart](../../../charts/app/README.md) runs an app on runtime version 9 as the image's user.
- Apps name the tag `9-11.0`, the app libraries' major and the .NET version, which every publish moves. The label
  `studio.altinn.forms-app.base-image` on an app's image names the base it was built on.

## Updates

Renovate opens a pull request when Microsoft's images change. One of squad kjøring merges it once its smoke test has
passed, after reading Microsoft's release notes when the .NET version changed.
[app-base-images.yaml](../../../.github/workflows/app-base-images.yaml) publishes the images on merge, and a manual run
moves `9-11.0` back to an earlier commit's images. Revert the bad commit too, or the next publish brings its images back.
