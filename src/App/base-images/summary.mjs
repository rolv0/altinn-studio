// Writes what a build changes, for the person who approves an update: per image, Microsoft's image it wraps and the
// .NET version, against the image apps get today. In a workflow run it goes to the run's summary page.
import { appendFileSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { here, variable } from './images.mjs';

const built = JSON.parse(readFileSync(join(here, 'images.json'), 'utf8'));
const rows = [];
const changed = new Set();
for (const image of built) {
  const published = await publishedDotnetVersion(image.moving);
  if (published !== image.dotnetVersion) changed.add(image.dotnetVersion);
  rows.push(
    `| \`${image.moving}\` | ${published ?? 'not published'} | ${image.dotnetVersion} | \`${image.upstream}\` |`,
  );
}
const lines = [
  '| Image | .NET apps get today | .NET in this build | Wraps |',
  '| --- | --- | --- | --- |',
  ...rows,
  '',
  ...[...changed].map((version) => {
    const minor = version.split('.').slice(0, 2).join('.');
    return `.NET ${version}: [release notes](https://github.com/dotnet/core/blob/main/release-notes/${minor}/${version}/${version}.md)`;
  }),
];
const output = lines.join('\n') + '\n';
if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, output);
else console.log(output);

/** The .NET version of the published image for linux/amd64, read from the registry, or undefined before a publish. */
async function publishedDotnetVersion(reference) {
  const [path, tag] = reference.replace(/^ghcr\.io\//, '').split(':');
  const token = (await (await fetch(`https://ghcr.io/token?scope=repository:${path}:pull`)).json())
    .token;
  const get = async (resource, accept) => {
    const response = await fetch(`https://ghcr.io/v2/${path}/${resource}`, {
      headers: { authorization: `Bearer ${token}`, accept },
    });
    return response.ok ? response.json() : undefined;
  };
  const index = await get(
    `manifests/${tag}`,
    'application/vnd.oci.image.index.v1+json, application/vnd.docker.distribution.manifest.list.v2+json',
  );
  const amd64 = index?.manifests?.find((manifest) => manifest.platform?.architecture === 'amd64');
  if (!amd64) return undefined;
  const manifest = await get(
    `manifests/${amd64.digest}`,
    'application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json',
  );
  const configuration = await get(`blobs/${manifest.config.digest}`, '*/*');
  return variable(configuration.config.Env, 'DOTNET_VERSION');
}
