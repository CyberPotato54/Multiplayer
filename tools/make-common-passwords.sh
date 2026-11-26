#!/usr/bin/env bash
# Builds Source/Common/Standalone/Accounts/common-passwords.txt. The build does not run this script.
# Source: SecLists Passwords/Common-Credentials/Pwdb_top-1000000.txt (MIT licence, Daniel Miessler and contributors).
# The plan named 10-million-password-list-top-1000000.txt, which SecLists no longer has under that name.
# Only printable ASCII lines are kept, so every entry is valid UTF-8.
set -euo pipefail
out="$(dirname "$0")/../Source/Common/Standalone/Accounts/common-passwords.txt"
src=https://raw.githubusercontent.com/danielmiessler/SecLists/master/Passwords/Common-Credentials/Pwdb_top-1000000.txt
tmp="$(mktemp)"; raw="$(mktemp)"
trap 'rm -f "$tmp" "$raw"' EXIT
curl -fsSL -o "$raw" "$src"
tr -d $'\r' < "$raw" \
  | LC_ALL=C awk 'length($0) >= 12 && length($0) <= 128 && $0 ~ /^[ -~]+$/ { print tolower($0) }' \
  | awk '!seen[$0]++' | head -n 5000 > "$tmp" || true
for extra in password1234 qwertyuiop12 123456789012; do
  grep -qx "$extra" "$tmp" || echo "$extra" >> "$tmp"
done
{
  echo "# Common passwords of 12 or more characters, lower case, most common first."
  echo "# Source: SecLists Passwords/Common-Credentials/Pwdb_top-1000000.txt, MIT licence (Daniel Miessler and contributors)."
  echo "# Made by tools/make-common-passwords.sh. The build does not run it."
  cat "$tmp"
} > "$out"
wc -l "$out"
