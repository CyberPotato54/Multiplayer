#!/usr/bin/env bash
# Checks that every place a release is written agrees with the source, then prints the release texts.
# It reads the version from Source/Common/Version.cs, the protocol from tools/protocol.sh and the build id from
# deploy/release-build.txt, so it works for the next release unchanged. It reads and prints; it writes, tags, pushes
# and uploads nothing. The texts (change note, Discord line, buildHint line, host command) are printed only when no
# check failed, and never in --ci mode.
# Usage: bash tools/release-check.sh [--repo DIR] [--ci] [--package PATH] [--private-remote NAME]
#                                    [--public-remote NAME] [--tagged] [--down-from HH:MM]
#   --repo DIR            the repository to read (default: the repository that holds this script)
#   --ci                  the consistency half only: no tag checks, no git, no texts. An unreleased CHANGELOG heading is
#                         allowed when it names the source version or the next patch, minor or major version of it.
#                         Without --ci every check is required: one that cannot run (git unreadable, a file absent) FAILs.
#   --package PATH        a folder that holds BUILD.txt, or the BUILD.txt itself (from tools/package-mod.sh)
#   --private-remote NAME also check the private tag lr-vX.Y.Z against that git remote
#   --public-remote NAME  check that the public tag vX.Y.Z is free on that remote (SKIP without the option)
#   --tagged              after tagging: the private tag must exist and be an ancestor of HEAD
#   --down-from HH:MM     the time for the Discord line
# Exit code: 0 when no check failed, 1 when a check failed, 2 on a usage mistake.
set -eu

usage() { sed -n '2,19p' "$0" | sed 's/^# \{0,1\}//'; }
usage_err() { echo "release-check: $1" >&2; echo "Try: bash $0 --help" >&2; exit 2; }

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
ci=0
tagged=0
package=""
private_remote=""
public_remote=""
down_from=""

while [ $# -gt 0 ]; do
  case "$1" in
    -h|--help) usage; exit 0 ;;
    --ci) ci=1; shift ;;
    --tagged) tagged=1; shift ;;
    --repo|--package|--private-remote|--public-remote|--down-from)
      [ $# -ge 2 ] || usage_err "$1 needs a value"
      case "$1" in
        --repo) repo="$2" ;;
        --package) package="$2" ;;
        --private-remote) private_remote="$2" ;;
        --public-remote) public_remote="$2" ;;
        --down-from) down_from="$2" ;;
      esac
      shift 2 ;;
    *) usage_err "unknown option $1" ;;
  esac
done

[ -d "$repo" ] || usage_err "--repo $repo is not a directory"
repo="$(cd "$repo" && pwd)"
if [ -n "$package" ] && [ ! -e "$package" ]; then usage_err "--package $package does not exist"; fi
if [ -n "$down_from" ] && ! printf '%s\n' "$down_from" | grep -Eq '^([01][0-9]|2[0-3]):[0-5][0-9]$'; then
  usage_err "--down-from needs a time as HH:MM, got $down_from"
fi

total=0
failed=0

# add STATUS ID TEXT: prints one check line and counts it.
add() {
  printf '%-4s %-22s %s\n' "$1" "$2" "$3"
  total=$((total + 1))
  if [ "$1" = FAIL ]; then failed=$((failed + 1)); fi
}

lf() { tr -d '\r' < "$1"; }
# The file as one line, so a sentence that wraps over two lines can be matched.
flat() { tr -d '\r' < "$1" | tr '\n' ' ' | sed -E 's/[[:space:]]+/ /g'; }

RE_VER='[0-9]+\.[0-9]+\.[0-9]+'

# first_match TEXT ERE: the first match of the pattern in the text, or nothing.
first_match() { printf '%s\n' "$1" | grep -oE -- "$2" | head -n 1 || true; }
# all_matches TEXT ERE: every match, one per line.
all_matches() { printf '%s\n' "$1" | grep -oE -- "$2" || true; }
# versions_in TEXT: every x.y.z in the text, one per line.
versions_in() { all_matches "$1" "$RE_VER"; }
# joined WORDS...: the words with ", " between them.
joined() { local s="$*"; printf '%s' "${s// /, }"; }
# eq_all EXPECTED VALUE...: prints the first value that differs and returns 1.
eq_all() {
  local want="$1" v
  shift
  for v in "$@"; do
    if [ "$v" != "$want" ]; then printf '%s' "$v"; return 1; fi
  done
  return 0
}

# --- the source ---------------------------------------------------------------------------------------------------
V="" P="" B=""
version_cs="$repo/Source/Common/Version.cs"
if [ -f "$version_cs" ]; then
  V="$(lf "$version_cs" | sed -n 's/.*SimpleVersion = "\([^"]*\)".*/\1/p' | head -n 1)"
fi
if printf '%s\n' "$V" | grep -Eq "^$RE_VER\$"; then
  add PASS source.version "Source/Common/Version.cs says $V."
else
  add FAIL source.version "Source/Common/Version.cs has no SimpleVersion of the form x.y.z (found '$V')."
  V="?"
fi

if p_out="$(bash "$repo/tools/protocol.sh" "$repo" 2>&1)" && printf '%s\n' "$p_out" | grep -Eq '^[0-9]{4}$'; then
  P="$p_out"
  add PASS source.protocol "tools/protocol.sh prints $P."
else
  add FAIL source.protocol "tools/protocol.sh did not print 4 digits: $(printf '%s' "$p_out" | head -n 1)"
  P="????"
fi

build_file="$repo/deploy/release-build.txt"
if [ -f "$build_file" ] && [ "$(lf "$build_file" | wc -l)" -eq 1 ] && lf "$build_file" | grep -Eqx '[0-9a-f]{7}'; then
  B="$(lf "$build_file")"
  add PASS source.build "deploy/release-build.txt says $B."
else
  add FAIL source.build "deploy/release-build.txt must be one line of 7 lowercase hex characters."
  B="???????"
fi

# --- the CHANGELOG ------------------------------------------------------------------------------------------------
# version_is_same_or_next HEADING SOURCE: true when HEADING equals SOURCE or is the next patch, the next minor (patch 0)
# or the next major (minor and patch 0) of SOURCE.
version_is_same_or_next() {
  local h="$1" s="$2" ha hb hc sa sb sc
  printf '%s\n' "$s" | grep -Eq "^$RE_VER\$" || return 1
  IFS=. read -r ha hb hc <<< "$h"
  IFS=. read -r sa sb sc <<< "$s"
  ha=$((10#$ha)); hb=$((10#$hb)); hc=$((10#$hc)); sa=$((10#$sa)); sb=$((10#$sb)); sc=$((10#$sc))
  [ "$ha.$hb.$hc" = "$sa.$sb.$sc" ] && return 0
  [ "$ha" -eq "$sa" ] && [ "$hb" -eq "$sb" ] && [ "$hc" -eq $((sc + 1)) ] && return 0
  [ "$ha" -eq "$sa" ] && [ "$hb" -eq $((sb + 1)) ] && [ "$hc" -eq 0 ] && return 0
  [ "$ha" -eq $((sa + 1)) ] && [ "$hb" -eq 0 ] && [ "$hc" -eq 0 ] && return 0
  return 1
}
check_changelog() {
  local f="$repo/CHANGELOG.md" h dated open
  if [ ! -f "$f" ]; then add FAIL changelog.heading "CHANGELOG.md is missing."; return; fi
  h="$(lf "$f" | grep -m 1 '^## v' || true)"
  dated='^## v([0-9]+\.[0-9]+\.[0-9]+) \(protocol ([0-9]{4})\), ([0-9]{4}-[0-9]{2}-[0-9]{2})$'
  # An unreleased heading may already name its protocol: '## vX.Y.Z (unreleased)' or '## vX.Y.Z (protocol N), unreleased'.
  open='^## v([0-9]+\.[0-9]+\.[0-9]+) (\(unreleased\)|\(protocol [0-9]{4}\), unreleased)$'
  if [[ "$h" =~ $dated ]]; then
    if [ "${BASH_REMATCH[1]}" != "$V" ]; then
      add FAIL changelog.heading "CHANGELOG.md top heading names ${BASH_REMATCH[1]}, Version.cs says $V."
    elif [ "${BASH_REMATCH[2]}" != "$P" ]; then
      add FAIL changelog.heading "CHANGELOG.md top heading names protocol ${BASH_REMATCH[2]}, protocol.sh says $P."
    else
      add PASS changelog.heading "CHANGELOG.md top heading is v$V, protocol $P."
    fi
  elif [[ "$h" =~ $open ]]; then
    if [ "$ci" = 1 ]; then
      if version_is_same_or_next "${BASH_REMATCH[1]}" "$V"; then
        add SKIP changelog.heading "CHANGELOG.md top heading is unreleased (v${BASH_REMATCH[1]}), allowed in --ci mode."
      else
        add FAIL changelog.heading "CHANGELOG.md unreleased heading names ${BASH_REMATCH[1]}, Version.cs says $V (the heading must name that or the next version)."
      fi
    else
      add FAIL changelog.heading "CHANGELOG.md: the top heading is still unreleased ($h)."
    fi
  else
    add FAIL changelog.heading "CHANGELOG.md has no top heading of the form '## vX.Y.Z (protocol N), YYYY-MM-DD' (found '$h')."
  fi
}

# --- the docs -----------------------------------------------------------------------------------------------------
# check_versions ID FILE WHAT TEXT: every version in TEXT (one per line) must equal V.
check_versions() {
  local id="$1" file="$2" what="$3" found="$4" vals
  # shellcheck disable=SC2086
  set -- $found
  if [ $# -eq 0 ]; then add FAIL "$id" "$file has no $what."; return; fi
  vals="$(joined "$@")"
  if eq_all "$V" "$@" > /dev/null; then
    add PASS "$id" "$file names $V ($# place$([ $# -eq 1 ] || echo s)), matching Version.cs."
  else
    add FAIL "$id" "$file names $vals, Version.cs says $V."
  fi
}

# check_sentence ID FILE ERE: the sentence (flattened text) holds two versions and a protocol, in this order.
check_sentence() {
  local id="$1" file="$2" ere="$3" text m nums x y n
  [ -f "$repo/$file" ] || { add FAIL "$id" "$file is missing."; return; }
  text="$(flat "$repo/$file")"
  m="$(first_match "$text" "$ere")"
  if [ -z "$m" ]; then add FAIL "$id" "$file has no sentence of the expected form (see tools/release-check.sh)."; return; fi
  nums="$(all_matches "$m" "$RE_VER|[0-9]{4}")"
  x="$(printf '%s\n' "$nums" | sed -n 1p)"
  y="$(printf '%s\n' "$nums" | sed -n 2p)"
  n="$(printf '%s\n' "$nums" | sed -n 3p)"
  if [ "$x" != "$V" ] || [ "$y" != "$V" ]; then
    add FAIL "$id" "$file names $x and $y, Version.cs says $V."
  elif [ "$n" != "$P" ]; then
    add FAIL "$id" "$file names protocol $n, protocol.sh says $P."
  else
    add PASS "$id" "$file names $V and protocol $P."
  fi
}

check_docs() {
  local text m
  if [ -f "$repo/README.md" ]; then
    text="$(flat "$repo/README.md")"
    m="$(first_match "$text" "The Workshop build of version $RE_VER is this repository.s v$RE_VER tag")"
    if [ -z "$m" ]; then
      add FAIL readme.version "README.md has no sentence 'The Workshop build of version X is this repository's vX tag'."
    else
      check_versions readme.version README.md "version" "$(versions_in "$m")"
    fi
  else
    add FAIL readme.version "README.md is missing."
  fi

  if [ -f "$repo/docs/hosting.md" ]; then
    text="$(flat "$repo/docs/hosting.md")"
    check_versions hosting.image docs/hosting.md "multiplayer:<version> image tag" \
      "$(all_matches "$text" "multiplayer:$RE_VER" | sed 's/^multiplayer://')"
  else
    add FAIL hosting.image "docs/hosting.md is missing."
  fi
  check_sentence hosting.protocol docs/hosting.md \
    "Image \`$RE_VER\` is the server of the Workshop build of version $RE_VER, which runs protocol [0-9]{4}"
  if [ -f "$repo/docs/hosting.md" ]; then
    m="$(first_match "$(flat "$repo/docs/hosting.md")" "starts with \`Build $RE_VER\\+\`")"
    if [ -z "$m" ]; then
      add FAIL hosting.buildline "docs/hosting.md has no text 'starts with \`Build X.Y.Z+\`'."
    else
      check_versions hosting.buildline docs/hosting.md "build line" "$(versions_in "$m")"
    fi
  else
    add FAIL hosting.buildline "docs/hosting.md is missing."
  fi

  if [ -f "$repo/docs/hosting-unraid.md" ]; then
    text="$(flat "$repo/docs/hosting-unraid.md")"
    m="$(first_match "$text" "Status: this runbook describes the release image of v$RE_VER, \`ghcr\\.io/[^:\`]+:$RE_VER\`")"
    if [ -z "$m" ]; then
      add FAIL unraid.status "docs/hosting-unraid.md has no 'Status: this runbook describes the release image of vX, \`ghcr.io/...:X\`' line."
    else
      check_versions unraid.status docs/hosting-unraid.md "version" "$(versions_in "$m")"
    fi
    check_versions unraid.image docs/hosting-unraid.md "multiplayer:<version> or git checkout v<version>" \
      "$( { all_matches "$text" "multiplayer:$RE_VER" | sed 's/^multiplayer://'
           all_matches "$text" "git checkout v$RE_VER" | sed 's/^git checkout v//'; } )"
  else
    add FAIL unraid.status "docs/hosting-unraid.md is missing."
    add FAIL unraid.image "docs/hosting-unraid.md is missing."
  fi
  check_sentence unraid.protocol docs/hosting-unraid.md \
    "Image \`$RE_VER\` is the server of the Workshop build of version $RE_VER \\(protocol [0-9]{4},"
}

# --- the image tags -----------------------------------------------------------------------------------------------
check_images() {
  local compose="$repo/Source/Server/docker-compose.yml" template="$repo/deploy/unraid/my-rimworld-mp.xml"
  local cimg="" repo_str timg
  if [ -f "$compose" ]; then
    cimg="$(lf "$compose" | sed -nE 's/^    image: (ghcr\.io\/[^:]+:[^ ]+)$/\1/p' | head -n 1)"
    if [ -z "$cimg" ]; then
      add FAIL compose.image "Source/Server/docker-compose.yml has no line '    image: ghcr.io/<path>:<tag>'."
    else
      check_versions compose.image Source/Server/docker-compose.yml "image tag" "${cimg##*:}"
    fi
  else
    add FAIL compose.image "Source/Server/docker-compose.yml is missing."
  fi
  if [ -f "$template" ]; then
    repo_str="$(flat "$template" | sed -nE 's/.*<Repository>([^<]*)<\/Repository>.*/\1/p')"
    timg="${repo_str##*:}"
    if [ -z "$repo_str" ]; then
      add FAIL template.image "deploy/unraid/my-rimworld-mp.xml has no <Repository> element."
    elif [ "$timg" != "$V" ]; then
      add FAIL template.image "deploy/unraid/my-rimworld-mp.xml names $timg, Version.cs says $V."
    elif [ "$repo_str" != "$cimg" ]; then
      add FAIL template.image "deploy/unraid/my-rimworld-mp.xml names $repo_str, docker-compose.yml names ${cimg:-nothing}."
    else
      add PASS template.image "deploy/unraid/my-rimworld-mp.xml names $repo_str, the same as docker-compose.yml."
    fi
  else
    add FAIL template.image "deploy/unraid/my-rimworld-mp.xml is missing."
  fi
}

# --- the package --------------------------------------------------------------------------------------------------
check_package() {
  local f="$package" pv pp
  if [ -z "$package" ]; then add SKIP package.build "no --package given."; return; fi
  if [ -d "$f" ]; then f="$f/BUILD.txt"; fi
  if [ ! -f "$f" ]; then add FAIL package.build "$f does not exist."; return; fi
  pv="$(lf "$f" | sed -n 's/^version=//p' | head -n 1)"
  pp="$(lf "$f" | sed -n 's/^protocol=//p' | head -n 1)"
  if [ "$pv" != "$V+$B" ]; then
    add FAIL package.build "BUILD.txt says version=$pv, expected $V+$B."
  elif [ "$pp" != "$P" ]; then
    add FAIL package.build "BUILD.txt says protocol=$pp, protocol.sh says $P."
  else
    add PASS package.build "BUILD.txt says version=$pv and protocol=$pp."
  fi
}

# --- the tags -----------------------------------------------------------------------------------------------------
check_tags() {
  local tag="lr-v$V" ptag="v$V" git_ok=0 out
  if [ "$ci" = 1 ]; then
    add SKIP tag.private.name "--ci mode does not look at tags."
    add SKIP tag.private.free "--ci mode does not look at tags."
    add SKIP tag.public.free "--ci mode does not look at tags."
    return
  fi
  if printf '%s\n' "$tag" | grep -Eq '^lr-v[0-9]+\.[0-9]+\.[0-9]+$'; then
    add PASS tag.private.name "the private tag is $tag."
  else
    add FAIL tag.private.name "the private tag $tag does not match lr-vX.Y.Z."
  fi
  if git -C "$repo" rev-parse --is-inside-work-tree > /dev/null 2>&1; then git_ok=1; fi
  if [ "$git_ok" = 0 ]; then
    add FAIL tag.private.free "git cannot read $repo as a work tree, so the tag $tag was not checked."
    if [ "$tagged" = 1 ]; then add FAIL tag.private.exists "git cannot read $repo as a work tree."; fi
    if [ -z "$public_remote" ]; then
      add SKIP tag.public.free "no --public-remote given."
    else
      add FAIL tag.public.free "git cannot read $repo as a work tree, so the tag $ptag was not checked."
    fi
    return
  fi
  if [ "$tagged" = 1 ]; then
    add SKIP tag.private.free "--tagged mode checks that the tag exists instead."
    if ! git -C "$repo" rev-parse -q --verify "refs/tags/$tag^{commit}" > /dev/null 2>&1; then
      add FAIL tag.private.exists "tag $tag does not exist in this repository."
    elif git -C "$repo" merge-base --is-ancestor "$tag" HEAD; then
      add PASS tag.private.exists "tag $tag exists and is an ancestor of HEAD."
    else
      add FAIL tag.private.exists "tag $tag exists but is not an ancestor of HEAD."
    fi
  else
    if [ -n "$(git -C "$repo" tag -l "$tag")" ]; then
      add FAIL tag.private.free "tag $tag already exists in this repository."
    elif [ -n "$private_remote" ]; then
      if ! out="$(git -C "$repo" ls-remote --tags "$private_remote" "refs/tags/$tag" 2>&1)"; then
        add FAIL tag.private.free "cannot read remote $private_remote: $(printf '%s' "$out" | head -n 1)"
      elif [ -n "$out" ]; then
        add FAIL tag.private.free "tag $tag already exists on remote $private_remote."
      else
        add PASS tag.private.free "tag $tag is free here and on $private_remote."
      fi
    else
      add PASS tag.private.free "tag $tag is free here."
    fi
  fi
  if [ -z "$public_remote" ]; then
    add SKIP tag.public.free "no --public-remote given."
  elif ! out="$(git -C "$repo" ls-remote --tags "$public_remote" "refs/tags/$ptag" 2>&1)"; then
    add FAIL tag.public.free "cannot read remote $public_remote: $(printf '%s' "$out" | head -n 1)"
  elif [ -n "$out" ]; then
    add FAIL tag.public.free "tag $ptag already exists on remote $public_remote."
  else
    add PASS tag.public.free "tag $ptag is free on $public_remote."
  fi
}

# --- the Workshop item --------------------------------------------------------------------------------------------
ITEM=""
HINT=""
check_workshop() {
  local f="$repo/About/PublishedFileId.txt" item hint_status=FAIL
  # The change note and the buildHint line need the item id, so a full run requires it. --ci allows its absence.
  if [ "$ci" = 1 ]; then hint_status=SKIP; fi
  if [ ! -f "$f" ]; then
    if [ "$ci" = 1 ]; then
      add SKIP workshop.item "About/PublishedFileId.txt is absent, allowed in --ci mode."
    else
      add FAIL workshop.item "About/PublishedFileId.txt is missing; the Workshop texts need the item id."
    fi
    add "$hint_status" workshop.hint "no item id, so no buildHint text."
    return
  fi
  item="$(lf "$f" | tr -d '\n' | sed -E 's/^[[:space:]]+//; s/[[:space:]]+$//')"
  if ! printf '%s\n' "$item" | grep -Eq '^[0-9]{1,19}$'; then
    add FAIL workshop.item "About/PublishedFileId.txt must hold 1 to 19 digits (found '$item')."
    add "$hint_status" workshop.hint "no valid item id, so no buildHint text."
    return
  fi
  ITEM="$item"
  add PASS workshop.item "About/PublishedFileId.txt says $ITEM."
  HINT="Get the mod: https://steamcommunity.com/sharedfiles/filedetails/?id=$ITEM"
  if [ "${#HINT}" -le 120 ] && printf '%s\n' "$HINT" | grep -Eq '^[ -~]+$'; then
    add PASS workshop.hint "the buildHint text is ${#HINT} printable ASCII characters."
  else
    add FAIL workshop.hint "the buildHint text must be printable ASCII, at most 120 characters."
  fi
}

# The release order has this many steps; docs/maintainer-ops.md must list the same number under "## Release order".
ORDER_STEPS=9
check_order() {
  local f="$repo/docs/maintainer-ops.md" n
  if [ ! -f "$f" ]; then
    if [ "$ci" = 1 ]; then
      add SKIP docs.order "docs/maintainer-ops.md is absent (public export), allowed in --ci mode."
    else
      add FAIL docs.order "docs/maintainer-ops.md is missing; a release is made from the private repository."
    fi
    return
  fi
  if ! lf "$f" | grep -qx '## Release order'; then
    add FAIL docs.order "docs/maintainer-ops.md has no '## Release order' heading."
    return
  fi
  n="$(lf "$f" | awk '/^## Release order$/ { on = 1; next } on && /^## / { exit } on && /^[0-9]+\. / { c++ } END { print c + 0 }')"
  if [ "$n" -eq "$ORDER_STEPS" ]; then
    add PASS docs.order "docs/maintainer-ops.md lists the $n steps of the release order."
  else
    add FAIL docs.order "docs/maintainer-ops.md lists $n numbered steps under 'Release order', this script prints $ORDER_STEPS."
  fi
}

check_changelog
check_docs
check_images
check_package
check_tags
check_workshop
check_order

echo "release-check: $total checks, $failed failed."

if [ "$failed" -eq 0 ] && [ "$ci" = 0 ]; then
  note="Build $V+$B, protocol $P"
  if [ -n "$down_from" ]; then
    down="The server is down from $down_from for about 10 minutes."
  else
    down="The server goes down shortly for about 10 minutes."
  fi
  echo
  echo "Workshop change note:"
  echo "$note"
  echo
  echo "Discord line:"
  echo "$note is out. Steam updates the mod by itself; restart RimWorld if it is open. $down"
  echo
  echo "buildHint line:"
  if [ -n "$ITEM" ]; then
    echo "buildHint = \"$HINT\""
  else
    echo "(no About/PublishedFileId.txt, so no hint)"
  fi
  echo
  echo "Host command:"
  echo "rwmp upgrade $B live --expect-build $V+$B --expect-protocol $P"
  echo
  echo "Release order:"
  echo "1. Prepare: bump the version, the protocol, the docs and the image tags; run release-check.sh; fix every FAIL."
  echo "2. Build the mod zip and the server image of the same commit (build id $B). Run workshop-release.sh --dry-run."
  echo "3. Staging first: rwmp upgrade $B staging, then the owner's login checks."
  echo "4. Tag the build commit lr-v$V and push to the private repository."
  echo "5. Set buildHint in the live settings.toml (the line above) and reload, so a game that cannot update yet reads where to get the mod."
  echo "6. Server first: rwmp upgrade $B live (add --warn 5 when someone is online)."
  echo "7. Within minutes: upload the Workshop item with the change note above. The server and the Steam copies must not stay apart."
  echo "8. Post the Discord line above. Join first as the owner so the server pins the mod list on the new build."
  echo "9. After the owner's join: public snapshot, public tag v$V, the GHCR image, the GitHub release."
fi

[ "$failed" -eq 0 ] || exit 1
exit 0
