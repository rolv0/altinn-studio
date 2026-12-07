// Runs a check of the globalization and time zone data, and the v9 app template, on the images build.mjs tagged. Both
// run with the security settings the app chart gives an app on runtime version 9, in
// charts/app/templates/deployment.yaml.
import { execFileSync } from 'node:child_process';
import {
  chmodSync,
  copyFileSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  writeFileSync,
} from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';
import { run } from '../images.mjs';

const here = import.meta.dirname;
const locked = [
  '--user',
  '1654:1654',
  '--read-only',
  '--tmpfs',
  '/tmp',
  '--cap-drop',
  'ALL',
  '--security-opt',
  'no-new-privileges',
];
const work = mkdtempSync(join(tmpdir(), 'forms-app-smoke-'));
const app = `forms-app-smoke-app-${process.pid}`;

try {
  run(['build', '--tag', 'forms-app-smoke-check', join(here, 'check')]);
  run(['run', '--rm', ...locked, 'forms-app-smoke-check']);

  copyTemplate(join(work, 'app'));
  copyFileSync(join(here, 'app.Dockerfile'), join(work, 'app', 'Dockerfile'));
  run(['build', '--tag', 'forms-app-smoke-app', join(work, 'app')]);

  // What the template's version of the app libraries reads at startup, which the runtime gives a deployed app.
  const secrets = join(work, 'secrets');
  mkdirSync(secrets);
  writeFileSync(join(secrets, 'maskinporten.json'), '{}');
  writeFileSync(
    join(secrets, 'app-codes.json'),
    JSON.stringify({
      AppCodes: {
        WorkflowEngineCallback: [
          {
            Id: 'smoke',
            Code: 'smoke-test-code-that-is-long-enough-to-sign',
            IssuedAt: '2026-01-01T00:00:00Z',
            ExpiresAt: '2100-01-01T00:00:00Z',
          },
        ],
      },
    }),
  );
  for (const path of [work, secrets]) chmodSync(path, 0o755);

  run(
    [
      'run',
      '--detach',
      '--name',
      app,
      ...locked,
      '--tmpfs',
      '/mnt/keys:mode=0777',
      '--volume',
      `${secrets}:/mnt/app-secrets:ro`,
      '--env',
      'ALTINN_KEYS_DIRECTORY=/mnt/keys',
      '--env',
      'RUNTIME_APP_SECRETS_DIR=/mnt/app-secrets',
      '--env',
      'RUNTIME_APP_SECRETS_MASKINPORTEN_FILENAME=maskinporten.json',
      '--env',
      'RUNTIME_APP_SECRETS_APPCODES_FILENAME=app-codes.json',
      '--publish',
      '127.0.0.1::5005',
      'forms-app-smoke-app',
    ],
    { capture: true },
  );
  const port = run(['port', app, '5005/tcp'], { capture: true }).split('\n')[0].split(':').at(-1);
  if (!(await answers(`http://127.0.0.1:${port}/health`))) {
    run(['logs', app], { check: false });
    throw new Error('The template app did not answer /health.');
  }
  console.log('The template app answers /health on the base images.');
} finally {
  run(['rm', '--force', app], { capture: true, check: false });
  run(['rmi', '--force', 'forms-app-smoke-check', 'forms-app-smoke-app'], {
    capture: true,
    check: false,
  });
  rmSync(work, { recursive: true, force: true });
}

/** Copies the v9 template as Designer copies it into a new app: its files in git, less those .releaseignore lists. */
function copyTemplate(target) {
  const template = join(here, '..', '..', 'template', 'v9', 'src');
  const ignored = readFileSync(join(template, '.releaseignore'), 'utf8')
    .split(/\r?\n/)
    .filter(Boolean);
  const files = execFileSync('git', ['ls-files', '-z'], { cwd: template, encoding: 'utf8' })
    .split('\0')
    .filter(Boolean);
  for (const file of files) {
    if (ignored.some((entry) => (entry.endsWith('/') ? file.startsWith(entry) : file === entry)))
      continue;
    mkdirSync(dirname(join(target, file)), { recursive: true });
    copyFileSync(join(template, file), join(target, file));
  }
}

/** Waits up to a minute for the app to answer, and gives up early once its container has stopped. */
async function answers(url) {
  for (let attempt = 0; attempt < 60; attempt++) {
    try {
      if ((await fetch(url)).ok) return true;
    } catch {
      // Not listening yet.
    }
    if (
      run(['inspect', '--format', '{{.State.Running}}', app], { capture: true, check: false }) !==
      'true'
    )
      return false;
    await sleep(1000);
  }
  return false;
}
