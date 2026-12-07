// What the build and the smoke test share: the images, their tag and the container tool.
import { spawnSync } from 'node:child_process';

// The tag apps name: the major of the app libraries the images are for, then the .NET version they carry.
export const line = '9-11.0';
export const repository = 'ghcr.io/altinn/altinn-studio';

// Each image with the variable that holds the .NET version of Microsoft's image it wraps.
export const images = [
  { name: 'forms-app-dotnet', versionVariable: 'ASPNET_VERSION' },
  { name: 'forms-app-dotnet-build', versionVariable: 'DOTNET_SDK_VERSION' },
];

const container = process.env.CONTAINER ?? 'docker';

/** Runs the container tool, and returns its output when capture is set. Throws when it fails. */
export function run(args, { capture = false, check = true } = {}) {
  const result = spawnSync(container, args, {
    stdio: capture ? ['ignore', 'pipe', 'inherit'] : 'inherit',
    encoding: 'utf8',
  });
  if (result.error) throw result.error;
  if (check && result.status !== 0)
    throw new Error(`${container} ${args[0]} exited with ${result.status}`);
  return capture ? result.stdout.trim() : '';
}
