# Shared GitHub release metadata and tag handling. The caller owns the publication lock.

release_index() {
  gh api --paginate "repos/$GH_REPO/releases?per_page=100" \
    --jq '.[] | select(.draft | not) | [(.prerelease | tostring), .tag_name] | @tsv'
}

latest_stable_tag() {
  awk '$1 == "false" && $2 ~ /^v(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*))(\.(0|[1-9][0-9]*))$/ {print $2}' | sort -V | tail -n 1
}

tag_commit() {
  local object type sha depth
  object=$(gh api "repos/$GH_REPO/git/ref/tags/$1" --jq '.object | [.type, .sha] | @tsv') || return 1
  for ((depth = 0; depth < 8; depth++)); do
    read -r type sha <<<"$object"
    [[ "$sha" =~ ^[0-9a-f]{40}$ ]] || return 1
    case "$type" in
      commit) printf '%s\n' "$sha"; return 0 ;;
      tag) object=$(gh api "repos/$GH_REPO/git/tags/$sha" --jq '.object | [.type, .sha] | @tsv') || return 1 ;;
      *) return 1 ;;
    esac
  done
  return 1
}

ensure_tag() {
  local tag=$1 sha=$2 resolved
  # Creation is atomic; a retry may keep an existing ref only if it resolves to the same commit.
  gh api --method POST "repos/$GH_REPO/git/refs" -f ref="refs/tags/$tag" -f sha="$sha" >/dev/null ||
    echo "Tag creation did not succeed; checking the existing $tag ref." >&2
  resolved=$(tag_commit "$tag") || { echo "Could not resolve tag $tag." >&2; return 1; }
  [[ "$resolved" == "$sha" ]] || { echo "Tag $tag points to a different commit ($resolved), not $sha." >&2; return 1; }
}

compare_status() {
  gh api "repos/$GH_REPO/compare/$1...$2" --jq .status
}
