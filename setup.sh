#!/bin/sh
# Creates .env from .env.example with a random JWT signing key. Works on macOS and Linux
# (POSIX sh, od, awk, mktemp; no openssl needed).
#
#   ./setup.sh
#
# Safe to run again: an existing .env is kept as it is, except that a Jwt__SigningKey still set to
# the placeholder from .env.example is replaced by a random key (the API refuses to start with it).
set -eu
cd "$(dirname "$0")"

placeholder='change-me-to-a-random-string-of-at-least-32-characters'
key_line_prefix='Jwt__SigningKey='

# 32 random bytes as 64 hex characters: safe in .env files and in Docker Compose interpolation.
key=$(od -An -tx1 -N32 /dev/urandom | tr -d ' \n')
if [ "${#key}" -ne 64 ]; then
  echo "setup.sh: could not read random bytes from /dev/urandom" >&2
  exit 1
fi

if [ ! -f .env ]; then
  cp .env.example .env
  chmod 600 .env
  echo "Created .env from .env.example."
fi

if grep -qx "${key_line_prefix}${placeholder}" .env || ! grep -q "^${key_line_prefix}" .env; then
  tmp=$(mktemp .env.XXXXXX)
  awk -v line="${key_line_prefix}${key}" -v prefix="${key_line_prefix}" '
    index($0, prefix) == 1 { print line; found = 1; next }
    { print }
    END { if (!found) print line }
  ' .env > "$tmp"
  chmod 600 "$tmp"
  mv "$tmp" .env
  echo "Set a random Jwt__SigningKey in .env."
else
  echo ".env already has its own Jwt__SigningKey; left unchanged."
fi

echo "Next: docker compose up --build -d"
