// The API address is entered on the login screen (no backend address is built into the APK).

// "192.168.1.20:8080" -> "http://192.168.1.20:8080". Returns null if it is not a plain http(s) origin.
export function normalizeServerUrl(input: string): string | null {
  let value = input.trim();
  if (!value) {
    return null;
  }
  if (!/^[a-z]+:\/\//i.test(value)) {
    value = `http://${value}`;
  }
  value = value.replace(/\/+$/, '');
  const match = /^(https?):\/\/([a-z0-9.-]+)(:(\d{1,5}))?$/i.exec(value);
  if (!match) {
    return null;
  }
  const port = match[4] ? Number(match[4]) : null;
  if (port !== null && (port < 1 || port > 65535)) {
    return null;
  }
  return value.toLowerCase();
}
