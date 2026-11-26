# FleetMonitor mobile (Android)

Bare React Native 0.87 (New Architecture), TypeScript. See the root README for the full setup.

```sh
npm install
npm test            # Jest: refresh de-duplication, API client, server URL, version merge, realtime client, map data
npx tsc --noEmit    # type check
npm run lint

npm run android     # debug build on a USB-connected phone or emulator (needs Metro: `npm start`)
cd android && ./gradlew assembleRelease   # standalone APK -> android/app/build/outputs/apk/release/app-release.apk
```

Layout: `src/api` (HTTP client, error types), `src/auth` (session: tokens, de-duplicated refresh),
`src/config` (server URL), `src/vehicles` (wire types, the version merge, map data, formatting: all pure),
`src/realtime` (SignalR connection loop, AppState lifecycle), `src/state` (zustand stores), `src/screens`,
`src/ui` (theme, small components, OSM style and attribution).
Native libraries are only touched in `src/services.ts`; everything else is plain TypeScript and unit-tested.
