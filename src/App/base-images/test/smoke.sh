#!/usr/bin/env bash
# Runs a check of the globalization and time zone data, and the v9 app template, on the images build.sh tagged. Both
# run with the security settings the app chart gives an app on runtime version 9, in
# charts/app/templates/deployment.yaml.
set -euo pipefail
cd "$(dirname "$0")"

container="${CONTAINER:-docker}"
work="$(mktemp -d)"
app="forms-app-smoke-app-$$"
cleanup() {
  "$container" rm --force "$app" > /dev/null 2>&1 || true
  "$container" rmi --force forms-app-smoke-check forms-app-smoke-app > /dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

locked=(--user 1654:1654 --read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges)

"$container" build --tag forms-app-smoke-check check
"$container" run --rm "${locked[@]}" forms-app-smoke-check

# The template as Designer copies it into a new app.
template=../../template/v9/src
rsync --recursive --exclude-from="$template/.releaseignore" --exclude-from="$template/.gitignore" \
  "$template/" "$work/app/"
cp app.Dockerfile "$work/app/Dockerfile"
"$container" build --tag forms-app-smoke-app "$work/app"

# What the template's version of the app libraries reads at startup, which the runtime gives a deployed app.
mkdir "$work/secrets"
echo '{}' > "$work/secrets/maskinporten.json"
cat > "$work/secrets/app-codes.json" << 'JSON'
{"AppCodes": {"WorkflowEngineCallback": [{"Id": "smoke", "Code": "smoke-test-code-that-is-long-enough-to-sign",
  "IssuedAt": "2026-01-01T00:00:00Z", "ExpiresAt": "2100-01-01T00:00:00Z"}]}}
JSON
chmod -R a+rX "$work/secrets"

"$container" run --detach --name "$app" "${locked[@]}" --tmpfs /mnt/keys:mode=0777 \
  --volume "$work/secrets:/mnt/app-secrets:ro" \
  --env ALTINN_KEYS_DIRECTORY=/mnt/keys \
  --env RUNTIME_APP_SECRETS_DIR=/mnt/app-secrets \
  --env RUNTIME_APP_SECRETS_MASKINPORTEN_FILENAME=maskinporten.json \
  --env RUNTIME_APP_SECRETS_APPCODES_FILENAME=app-codes.json \
  --publish 127.0.0.1::5005 forms-app-smoke-app > /dev/null
port="$("$container" port "$app" 5005/tcp | head -1 | sed 's/.*://')"
for _ in $(seq 60); do
  if curl --silent --fail "http://127.0.0.1:$port/health" > /dev/null; then
    echo "The template app answers /health on the base images."
    exit 0
  fi
  if [ "$("$container" inspect --format '{{.State.Running}}' "$app")" != true ]; then
    break
  fi
  sleep 1
done
"$container" logs "$app" >&2
echo "The template app did not answer /health." >&2
exit 1
