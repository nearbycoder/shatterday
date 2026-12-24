#!/usr/bin/env bash
# Publish the website, and the browser version under play/, to the gh-pages branch, which GitHub Pages serves at
# https://nearbycoder.github.io/shatterday/. Only gh-pages is pushed: the build stays out of main's history.
#   tools/publish-site.sh           → the current commit's site/ folder; play/ stays as it is online
#   tools/publish-site.sh --play    → the same, with builds/web (tools/build-web.sh) as the new play/
# To deploy from Actions instead, copy docs/ci/pages.yml.example to .github/workflows/pages.yml and
# set Settings → Pages → Source to "GitHub Actions". Pushing a workflow file needs a token with the `workflow` scope.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
git fetch -q origin gh-pages
LIVE=$(git rev-parse origin/gh-pages)

# stop if the live site has something this checkout has never had (published from elsewhere): merge it into site/ first
IDX=$(mktemp); trap 'rm -f "$IDX"' EXIT
GIT_INDEX_FILE=$IDX git read-tree "$LIVE"
GIT_INDEX_FILE=$IDX git rm -rq --cached --ignore-unmatch play
LIVE_SITE=$(GIT_INDEX_FILE=$IDX git write-tree)
KNOWN=$(git log --format=%H -- site | while read -r c; do git rev-parse "$c:site" 2>/dev/null || true; done)
grep -q "$LIVE_SITE" <<<"$KNOWN" || { echo "the live site isn't any version of site/ here: merge its changes first" >&2; exit 1; }

BASE=$(git subtree split -q --prefix site HEAD)
GIT_INDEX_FILE=$IDX git read-tree "$BASE"
if [ "${1:-}" = "--play" ]; then
  [ -f builds/web/index.html ] || { echo "no builds/web: run tools/build-web.sh" >&2; exit 1; }
  (cd builds/web && find . -type f -printf '%P\n' | while read -r f; do printf '100644 %s 0\tplay/%s\n' "$(git -C "$ROOT" hash-object -w "builds/web/$f")" "$f"; done) | GIT_INDEX_FILE=$IDX git update-index --index-info
elif git rev-parse -q --verify "$LIVE:play" >/dev/null; then
  GIT_INDEX_FILE=$IDX git read-tree --prefix=play/ "$LIVE:play"
fi
TREE=$(GIT_INDEX_FILE=$IDX git write-tree)
# one commit on top of the site's own history, replaced each time, so old builds don't pile up in the repository
SHA=$(git commit-tree "$TREE" -p "$BASE" -m "The browser version, under play/" -m "Built from $(git rev-parse --short HEAD) by tools/build-web.sh." ${COMMIT_TRAILER:+-m "$COMMIT_TRAILER"})
git push --force-with-lease=gh-pages:"$LIVE" origin "$SHA:refs/heads/gh-pages"
echo "published site/$([ "${1:-}" = "--play" ] && echo " and play/") ($SHA) to gh-pages"
