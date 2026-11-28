#!/bin/sh
# Creates .env from .env.example with random secrets. Works on macOS and Linux
# (POSIX sh, od, awk, mktemp; no openssl needed).
#
#   ./setup.sh
#
# New .env: random Jwt__SigningKey, POSTGRES_PASSWORD, MQTT_BACKEND_PASSWORD and MQTT_SIMULATOR_PASSWORD.
# Existing .env: kept as it is, except that a Jwt__SigningKey still set to the placeholder from .env.example
# is replaced by a random key (the API refuses to start with it). Passwords in an existing .env are never
# changed: PostgreSQL keeps the password it was initialised with in its volume, so a new one would lock
# the API out of an existing database.
set -eu
cd "$(dirname "$0")"

placeholder='change-me-to-a-random-string-of-at-least-32-characters'

# 32 random bytes as 64 hex characters: safe in .env files, in Docker Compose interpolation, in the
# PostgreSQL connection string and in the Mosquitto password file.
random_hex() {
  value=$(od -An -tx1 -N32 /dev/urandom | tr -d ' \n')
  if [ "${#value}" -ne 64 ]; then
    echo "setup.sh: could not read random bytes from /dev/urandom" >&2
    exit 1
  fi
  printf '%s' "$value"
}

# Sets NAME=VALUE in .env: replaces the line that starts with NAME=, or appends one.
set_value() {
  tmp=$(mktemp .env.XXXXXX)
  awk -v line="$1=$2" -v prefix="$1=" '
    index($0, prefix) == 1 { print line; found = 1; next }
    { print }
    END { if (!found) print line }
  ' .env > "$tmp"
  chmod 600 "$tmp"
  mv "$tmp" .env
}

if [ ! -f .env ]; then
  cp .env.example .env
  chmod 600 .env
  for name in Jwt__SigningKey POSTGRES_PASSWORD MQTT_BACKEND_PASSWORD MQTT_SIMULATOR_PASSWORD; do
    value=$(random_hex) # a separate assignment, so set -e stops the script if random_hex fails
    set_value "$name" "$value"
  done
  echo "Created .env from .env.example with a random JWT signing key and random database and broker passwords."
elif grep -qx "Jwt__SigningKey=${placeholder}" .env || ! grep -q "^Jwt__SigningKey=" .env; then
  value=$(random_hex)
  set_value Jwt__SigningKey "$value"
  echo "Set a random Jwt__SigningKey in .env; everything else is unchanged."
else
  echo ".env already exists and has its own Jwt__SigningKey; left unchanged."
fi

echo "Next: docker compose up --build -d"
