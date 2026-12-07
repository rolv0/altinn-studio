# Forms app base images

The images a v9 app's Dockerfile builds on: `forms-app-dotnet-build` for the build stage and `forms-app-dotnet` for the
last. Studio owns them, so a fix to .NET, its time zone and globalization data or the user an app runs as reaches every
app at its next release, without a change in the app's source.

- They wrap Microsoft's Ubuntu Chiseled images. The last stage's image has no shell, so an app's last stage only copies
  files.
- The [app chart](../../../charts/app/README.md) runs an app on runtime version 9 as the user these images have.
- Each folder here is a tag apps name: the app libraries' major, then the .NET version. Every publish moves it. A new
  .NET version gets a folder of its own, so the old one keeps getting fixes while apps move. The label
  `studio.altinn.forms-app.base-image` on an app's image names the base it was built on.

## Updates

Renovate opens a pull request when Microsoft's images change. The build refuses an image Microsoft has not signed. One
of squad kjøring merges the pull request once its smoke test has passed. The run's summary shows the .NET version apps get before and after, with Microsoft's release notes when it
changes. [app-base-images.yaml](../../../.github/workflows/app-base-images.yaml) publishes the images on merge. A bad
image is fixed by the next commit, as everything else is.
