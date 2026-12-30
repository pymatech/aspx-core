#!/bin/sh
# Fetches the pinned eShopModernizing Web Forms sample into the ignored external/ directory.
set -eu

revision=63bc9ec4414d7e281dc9f9d7bdcf70030950457d
target="$(cd "$(dirname "$0")/../.." && pwd)/external/eShopModernizing"

if [ ! -d "$target/.git" ]; then
    git clone --filter=blob:none --no-checkout https://github.com/dotnet-architecture/eShopModernizing.git "$target"
    git -C "$target" sparse-checkout set eShopLegacyWebFormsSolution
fi
git -C "$target" checkout --quiet "$revision"
echo "eShopModernizing $revision is ready in $target"
