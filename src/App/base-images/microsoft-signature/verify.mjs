// Verifies Microsoft's Notary signatures on an image the base images wrap, so that a digest that Microsoft did not sign
// fails the build. As Microsoft's .NET image docs ask, it verifies the multi-platform index and the manifest of each
// platform we build, by digest. The trust policy and the root certificates are pinned here.
import { spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const here = import.meta.dirname;
const platforms = ['amd64', 'arm64'];

/** Throws unless Microsoft signed the image at the reference, such as mcr.microsoft.com/dotnet/sdk:11.0@sha256:…. */
export async function verifyMicrosoftSignature(reference) {
  const [named, digest] = reference.split('@');
  const name = named.replace(/:[^/]*$/, '');
  if (!name.startsWith('mcr.microsoft.com/') || !digest) {
    throw new Error(`${reference} is not a Microsoft image pinned by digest`);
  }
  const response = await fetch(`https://${name.replace('/', '/v2/')}/manifests/${digest}`, {
    headers: {
      accept:
        'application/vnd.oci.image.index.v1+json, application/vnd.docker.distribution.manifest.list.v2+json',
    },
  });
  if (!response.ok) throw new Error(`${reference}: ${response.status} from the registry`);
  const platformDigests = (await response.json()).manifests
    .filter(
      (manifest) =>
        manifest.platform?.os === 'linux' && platforms.includes(manifest.platform.architecture),
    )
    .map((manifest) => manifest.digest);
  if (platformDigests.length !== platforms.length) {
    throw new Error(`${reference} has no image for each of ${platforms.join(', ')}`);
  }

  // Notation reads its trust store and policy from the user's configuration directory, so a folder of our own stands in
  // for it on each operating system.
  const configuration = mkdtempSync(join(tmpdir(), 'notation-'));
  const env = {
    ...process.env,
    XDG_CONFIG_HOME: configuration,
    HOME: configuration,
    APPDATA: configuration,
  };
  const notation = (...args) => {
    const result = spawnSync('notation', args, { env, stdio: 'inherit' });
    if (result.error?.code === 'ENOENT')
      throw new Error(
        'Install notation: https://notaryproject.dev/docs/user-guides/installation/cli/',
      );
    if (result.error) throw result.error;
    if (result.status !== 0) throw new Error(`notation ${args[0]} exited with ${result.status}`);
  };
  try {
    notation(
      'certificate',
      'add',
      '--type',
      'ca',
      '--store',
      'microsoft-supply-chain',
      join(here, 'supply-chain-rsa-root-ca-2022.pem'),
    );
    notation(
      'certificate',
      'add',
      '--type',
      'tsa',
      '--store',
      'microsoft-supply-chain',
      join(here, 'root-certificate-authority-2010.pem'),
    );
    notation('policy', 'import', '--force', join(here, 'trustpolicy.json'));
    for (const signed of [digest, ...platformDigests]) notation('verify', `${name}@${signed}`);
  } finally {
    rmSync(configuration, { recursive: true, force: true });
  }
}
