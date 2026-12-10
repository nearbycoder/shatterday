#!/usr/bin/env bash
# Publish site/ to the gh-pages branch, which GitHub Pages serves at https://nearbycoder.github.io/shatterday/.
#   tools/publish-site.sh            → pushes the current commit's site/ folder
# To deploy from Actions instead, copy docs/ci/pages.yml.example to .github/workflows/pages.yml and
# set Settings → Pages → Source to "GitHub Actions". Pushing a workflow file needs a token with the `workflow` scope.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
SHA=$(git subtree split --prefix site HEAD)
git push origin "$SHA:refs/heads/gh-pages" --force
echo "published site/ ($SHA) to gh-pages"
