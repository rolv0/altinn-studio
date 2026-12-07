#!/usr/bin/env bash
# Builds both images for this machine's architecture, tagged with their line and their immutable tag. images.txt gets
# a line per image: its immutable reference, then the reference apps name.
set -euo pipefail
cd "$(dirname "$0")"

container="${CONTAINER:-docker}"
repository=ghcr.io/altinn/altinn-studio
line="${LINE:?}"
commit="${COMMIT:-$(git rev-parse --short=10 HEAD)}"
read -r -a flags <<< "${BUILD_FLAGS:-}"

: > images.txt
# Each image with the variable that holds the .NET version of the image it wraps.
for image in "forms-app-dotnet ASPNET_VERSION" "forms-app-dotnet-build DOTNET_SDK_VERSION"; do
  read -r name variable <<< "$image"
  upstream="$(sed -n 's/^FROM \([^ ]*\).*/\1/p' "$name/Dockerfile")"
  "$container" pull --quiet "$upstream" > /dev/null
  version="$("$container" image inspect --format '{{range .Config.Env}}{{println .}}{{end}}' "$upstream" |
    sed -n "s/^${variable}=//p")"
  if [ -z "$version" ]; then
    echo "$upstream sets no $variable" >&2
    exit 1
  fi
  # The tag apps name is the line, such as 9-11.0. The immutable tag adds the upstream version and the commit.
  if [[ "$version" != "${line#*-}".* ]]; then
    echo "$upstream carries .NET $version, which is not the line $line" >&2
    exit 1
  fi
  immutable="$repository/$name:${line%%-*}-$version-$commit"
  "$container" build "${flags[@]}" --build-arg "BASE_IMAGE=$immutable" \
    --tag "$immutable" --tag "$repository/$name:$line" "$name"
  echo "$immutable $repository/$name:$line" >> images.txt
done
cat images.txt
