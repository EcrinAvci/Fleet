#!/bin/sh
# Builds the Mosquitto password and ACL files from environment variables, then starts the broker.
# Two users only: the backend (read) and the simulator (write). Per-vehicle credentials are out of scope.
set -eu

: "${MQTT_BACKEND_USERNAME:?MQTT_BACKEND_USERNAME is required}"
: "${MQTT_BACKEND_PASSWORD:?MQTT_BACKEND_PASSWORD is required}"
: "${MQTT_SIMULATOR_USERNAME:?MQTT_SIMULATOR_USERNAME is required}"
: "${MQTT_SIMULATOR_PASSWORD:?MQTT_SIMULATOR_PASSWORD is required}"

GEN=/mosquitto/generated
mkdir -p "$GEN"
rm -f "$GEN/passwd"
touch "$GEN/passwd"

# -b: password from the command line (only visible inside this container).
mosquitto_passwd -b "$GEN/passwd" "$MQTT_BACKEND_USERNAME" "$MQTT_BACKEND_PASSWORD"
mosquitto_passwd -b "$GEN/passwd" "$MQTT_SIMULATOR_USERNAME" "$MQTT_SIMULATOR_PASSWORD"

cat > "$GEN/acl" <<EOF
user $MQTT_BACKEND_USERNAME
topic read vehicles/#

user $MQTT_SIMULATOR_USERNAME
topic write vehicles/#
EOF

# Mosquitto drops privileges to the "mosquitto" user and refuses world-readable secret files.
chown -R mosquitto:mosquitto "$GEN" /mosquitto/data
chmod 0700 "$GEN"
chmod 0600 "$GEN/passwd" "$GEN/acl"

exec mosquitto -c /mosquitto/config/mosquitto.conf
