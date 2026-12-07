// Builds both images for this machine's architecture, tagged with their line and their immutable tag. images.txt gets
// a line per image: its immutable reference, then the reference apps name.
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { images, line, repository, run } from './images.mjs';

const here = import.meta.dirname;
const commit =
  process.env.COMMIT ??
  execFileSync('git', ['rev-parse', '--short=10', 'HEAD'], { encoding: 'utf8' }).trim();
const flags = (process.env.BUILD_FLAGS ?? '').split(/\s+/).filter(Boolean);
const [major, dotnet] = line.split('-');

const built = [];
for (const { name, versionVariable } of images) {
  const dockerfile = readFileSync(join(here, name, 'Dockerfile'), 'utf8');
  const upstream = dockerfile.match(/^FROM (\S+)/m)[1];
  run(['pull', '--quiet', upstream], { capture: true });
  const environment = run(['image', 'inspect', '--format', '{{json .Config.Env}}', upstream], {
    capture: true,
  });
  const version = JSON.parse(environment)
    .find((variable) => variable.startsWith(`${versionVariable}=`))
    ?.slice(versionVariable.length + 1);
  if (!version) throw new Error(`${upstream} sets no ${versionVariable}`);
  if (!version.startsWith(`${dotnet}.`))
    throw new Error(`${upstream} carries .NET ${version}, which is not the line ${line}`);

  // The immutable tag adds the upstream version and the commit, such as 9-11.0.0-7ffe7a958a.
  const immutable = `${repository}/${name}:${major}-${version}-${commit}`;
  run([
    'build',
    ...flags,
    '--build-arg',
    `BASE_IMAGE=${immutable}`,
    '--tag',
    immutable,
    '--tag',
    `${repository}/${name}:${line}`,
    join(here, name),
  ]);
  built.push(`${immutable} ${repository}/${name}:${line}`);
}
writeFileSync(join(here, 'images.txt'), built.join('\n') + '\n');
console.log(built.join('\n'));
