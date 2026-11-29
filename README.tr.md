# FleetMonitor

[![CI](https://github.com/EcrinAvci/Fleet/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/EcrinAvci/Fleet/actions/workflows/ci.yml)

English: [README.md](README.md)

Bir operasyon ekibinin uzaktaki araçları (drone'ları) izlemesini sağlayan backend servisi ve Android uygulaması:
kayıtlı araçlar, operasyonel durum, konum, canlı telemetri ve geçmiş; erişim filoya ve role göre kısıtlı.

Teknik kararlar, varsayımlar ve ödünleşimler: [docs/TECHNICAL_DECISIONS.tr.md](docs/TECHNICAL_DECISIONS.tr.md).

## Demo videosu

[Demoyu izle (3:21)](https://drive.google.com/file/d/1LNlEy3jnZMnGWtuvf8GgpwQdoHA-cdHB/view?usp=sharing)

Video gerçek bir Android telefonda, anlatımsız olarak çekildi. "Mac'te" yazan adımlar, çekim sırasında terminalde çalıştırıldı.

| Süre | Ne oluyor? |
| --- | --- |
| 0:00 | `operator.all` (Operator, iki filo) ile giriş yapılıyor. İstanbul ve Ankara'daki altı drone haritada canlı olarak hareket ediyor. |
| 1:07 | Mac'te: `docker compose stop simulator`. Bütün drone'lar griye dönüyor (offline). |
| 1:20 | Mac'te: `docker compose start simulator`. Drone'lar tekrar online oluyor. |
| 1:35 | Mac'te: `docker compose restart api`. Banner önce "Reconnecting…", sonra "Live" gösteriyor; veri kaybı olmuyor. |
| 1:45 | Telefonda uçak modu açılıyor: banner "Offline – data from … ago" gösteriyor, bağlantı geri gelince "Live"a dönüyor. |
| 2:47 | `viewer.ank` (Viewer, sadece Ankara) ile giriş yapılıyor. Sadece Ankara'daki üç drone görünüyor; detay ekranında telemetri, rota ve olay geçmişi yok. |
| 3:12 | Uygulama kapatılıp tekrar açılıyor: tekrar giriş yapmaya gerek kalmadan oturum geri yükleniyor. |

## Ekran görüntüleri

Demo videosundan kareler: ilk üçünde `operator.all` (Operator, iki filo), son ikisinde `viewer.ank` (Viewer, sadece
Ankara).

| Operator haritası | Simülatör durduruldu | Telefon offline | Viewer haritası | Viewer detay ekranı |
| --- | --- | --- | --- | --- |
| <img src="docs/screenshots/01-operator-map.png" width="160" alt="Operator map"> | <img src="docs/screenshots/02-drones-offline.png" width="160" alt="Drones offline"> | <img src="docs/screenshots/03-offline-banner.png" width="160" alt="Offline banner"> | <img src="docs/screenshots/04-viewer-map.png" width="160" alt="Viewer map"> | <img src="docs/screenshots/05-viewer-detail.png" width="160" alt="Viewer detail"> |
| Harita Ankara'ya yakınlaştırılmış: oradaki üç drone durumlarına göre renkli (Active, Charging, gri Offline). | Bütün drone'lar griye dönüyor (offline). | Banner verinin ne kadar eski olduğunu gösteriyor. | Sadece Ankara'daki üç drone. | Sadece özet: telemetri, rota ve olay geçmişi yok. |

## Hızlı başlangıç

```sh
./setup.sh                           # creates .env from .env.example with a random JWT key and passwords
docker compose up --build -d         # postgres, mosquitto, api, simulator
curl http://localhost:8080/api/health    # -> Healthy
```

Ardından Android uygulamasını kurun ([Mobil uygulama](#mobil-uygulama)), sunucu olarak `<laptop LAN IP>:8080` girin
ve bir [seed kullanıcısıyla](#seed-kullanıcıları-sadece-demo-seed__enabledtrue) giriş yapın, örneğin
`operator.ist@demo.local` / `Demo123!`.

## Mimari (kısa)

- **Backend**: ASP.NET Core (.NET 10) modüler monolit; EF Core üzerinden PostgreSQL (migration'lar açılışta uygulanır).
- **Auth**: ASP.NET Core Identity (parola hash'leme, hesap kilitleme) + kendi JWT access token'ları (15 dk) ve her kullanımda yenilenen (rotating) refresh token'lar (7 gün, hash'lenerek saklanır).
- **Araçlar → backend**: MQTT 5 (Eclipse Mosquitto), QoS 1. API, MQTTnet ile kalıcı (persistent) bir oturum açarak abone olur ve her mesajı ancak PostgreSQL'e commit edildikten sonra onaylar (at-least-once; tekrarlanan mesajlar `seq` ile ayıklanır).
- **Backend → uygulama**: SignalR hub'ı `/hubs/vehicles`; sunucu her bağlantıyı kendi filo gruplarına koyar (özet veya tam payload) ve her durum ve bağlantı değişikliğini push eder.
- **Mobil**: bare React Native (TypeScript), Android APK. REST snapshot'ı ve SignalR push'ları, araç başına bir
  `version` ile birleştirilir; OpenStreetMap tile'larıyla MapLibre.
- **Simülatör**: drone'ların yerine geçen .NET konsol uygulaması (her drone için bir MQTT istemcisi ve bir Last Will).

![Sistem mimarisi](docs/architecture.png)

```
 simulator ──MQTT (QoS 1)──► mosquitto ──► API ──EF Core──► PostgreSQL
 (6 drones,                              │  modules: Auth, Access, Vehicles,
  Last Will each)                        │  Ingest, Realtime, Admin
                                         ├──REST /api/*──────────► Android app
                                         └──SignalR /hubs/vehicles─►  (snapshot + live pushes)
```

Depo yapısı: `backend/` (API ve testler), `simulator/`, `mobile/`, `infra/mosquitto/` (broker yapılandırması),
`docker-compose.yml`, `.env.example`, `docs/`.

## Gereksinimler

| Araç | Kullanılan sürüm | Ne için gerekli |
| --- | --- | --- |
| Docker Desktop (veya Docker Engine), Compose v2 ile | 29.x, Compose 5.x | Stack'i çalıştırmak; backend testleri (Testcontainers) |
| .NET SDK | 10.0 | Backend testleri, API'yi Docker dışında çalıştırmak |
| Node.js | 22 LTS (≥ 22.11) | Mobil uygulama: kurulum, testler, JavaScript bundle'ı |
| JDK | 17 | APK derlemek |
| Android SDK | platform 37, build-tools, NDK (eksik parçaları Gradle indirir) | APK derlemek; kurmak için `adb` |

Backend'i ve simülatörü çalıştırmak için sadece Docker yeterli. Docker'a en az ~4 GB boş disk alanı bırakın: ilk
build .NET SDK imajını indirir.

## Yapılandırma

Bütün yapılandırma ortam değişkenlerinden gelir. `docker compose` bunları `.env` dosyasından okur:

```sh
./setup.sh    # creates .env from .env.example with a random Jwt__SigningKey and passwords (macOS and Linux)
```

Yeni oluşturulan `.env` dosyasında `Jwt__SigningKey`, `POSTGRES_PASSWORD`, `MQTT_BACKEND_PASSWORD` ve
`MQTT_SIMULATOR_PASSWORD` rastgele üretilir. `setup.sh` tekrar çalıştırılabilir: var olan bir `.env` dosyasını korur
ve sadece hâlâ placeholder olan `Jwt__SigningKey` değerini değiştirir. Var olan bir `.env` dosyasındaki parolalara
hiç dokunmaz, çünkü PostgreSQL ilk açıldığı paroladan volume'ünde saklar. Script kullanmadan: `cp .env.example .env`
yapın ve `Jwt__SigningKey` değerini kendiniz ayarlayın (örneğin `openssl rand -hex 32`). API placeholder anahtarla
açılmayı reddeder, çünkü herkesin bildiği bir anahtarla herkes token imzalayabilir. `.env.example` içindeki placeholder
parolalar da çalışır, ama sadece yerel bir demo için.

| Değişken | Amaç |
| --- | --- |
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | Veritabanı adı ve kimlik bilgileri |
| `MQTT_BACKEND_USERNAME` / `_PASSWORD` | API'nin broker kullanıcısı (`vehicles/#` okur) |
| `MQTT_SIMULATOR_USERNAME` / `_PASSWORD` | Simülatörün broker kullanıcısı (`vehicles/#` yazar) |
| `ASPNETCORE_ENVIRONMENT` | Varsayılan `Production` (hata yanıtlarında stack trace yok) |
| `API_PORT` | API'nin host portu (varsayılan `8080`, LAN'dan erişilebilir) |
| `POSTGRES_HOST_PORT`, `MQTT_HOST_PORT` | Postgres / Mosquitto host portları (sadece `127.0.0.1`'e bağlı) |
| `Jwt__SigningKey` | Access token'lar için HMAC-SHA256 anahtarı, en az 32 karakter; `./setup.sh` üretir. Bu değer yoksa veya `.env.example` placeholder'ıysa API açılmaz |
| `Seed__Enabled` | **Sadece demo.** `true` ise açılışta eksik olan demo filolarını, drone'ları ve kullanıcıları oluşturur (idempotent; hiçbir şeyin üzerine yazmaz). Varsayılan `false` |
| `SIM_INTERVAL_MS` | Drone başına telemetri aralığı (varsayılan `1000`) |
| `SIM_RANDOM_SEED` | Rotalar ve kesintiler için seed; demolar tekrarlanabilir olsun diye (varsayılan `42`) |
| `SIM_DROP_EVERY_SECONDS`, `SIM_SILENCE_EVERY_SECONDS`, `SIM_OUTAGE_SECONDS` | Her *drop* saniyede bir drone bağlantısını kaybeder (broker onun Last Will'ini yayınlar); her *silence* saniyede bir drone bağlı kalır ama hiçbir şey göndermez; her kesinti *outage* saniye sürer. `0` o kesinti türünü kapatır |

API'nin broker ayarlarını (`Mqtt__Host`, `Mqtt__Username`, `Mqtt__Password`) `docker-compose.yml` yukarıdaki
değişkenlerden doldurur.

Diğer ayarların varsayılanları `backend/src/FleetMonitor.Api/appsettings.json` dosyasında; aynı yolla
değiştirilebilirler (`Jwt__AccessTokenMinutes`, `Jwt__RefreshTokenDays`, `LoginRateLimit__PermitLimit`, `LoginRateLimit__WindowSeconds`).

## Çalıştırma

```sh
docker compose up --build
curl http://localhost:8080/api/health     # -> 200 "Healthy" (503 if the database is unreachable)
```

Bu komut PostgreSQL, Mosquitto, API ve simülatörü başlatır. Birkaç saniye içinde altı demo drone saniyede bir
telemetri göndermeye başlar; `vehicle_states` her saniye değişir:

```sh
docker compose exec postgres psql -U fleetmonitor -d fleetmonitor \
  -c "select v.code, s.status, s.connectivity, s.battery_pct, s.last_telemetry_at from vehicle_states s join vehicles v on v.id = s.vehicle_id order by 1"
```

`/api/health`, API broker'a bağlı değilken `Degraded` (yine HTTP 200), veritabanına ulaşılamadığında `Unhealthy`
(503) döner. OpenAPI dokümanı `http://localhost:8080/openapi/v1.json` adresinde.

Veriler `postgres-data` volume'ünde tutulur, yani yeniden başlatmalarda kaybolmaz. `docker compose down -v` hepsini siler.

### Bir şey bozulduğunda ne oluyor?

| Durum | Davranış |
| --- | --- |
| API durdu veya yeniden başlıyor | Broker, API'nin kalıcı oturumunu tutar ve telemetriyi kuyrukta bekletir (20.000 mesaja kadar; saniyede 6 mesajla yaklaşık 55 dk). API açılınca biriken mesajlar sırayla işlenir; hiçbir şey kaybolmaz ve son durum asla geriye gitmez. |
| API mesajı kaydettikten sonra ama onaylamadan önce çöküyor | Broker mesajı tekrar gönderir; (`vehicle_id`, `seq`) üzerindeki unique index ikinci kopyayı etkisiz bırakır. |
| Veritabanına kısa bir süre ulaşılamıyor | Mesaj backoff ile tekrar denenir ve onaylanmaz; geri kalanını broker tutar. |
| Broker'a ulaşılamıyor | API üstel backoff ile (en fazla 30 s) yeniden bağlanır ve tekrar abone olur; bu sırada health `Degraded` gösterir. |
| API açılırken veritabanı henüz hazır değil (örneğin Docker yeniden başladıktan sonra) | API backoff ile 60 s'ye kadar dener (`Database__StartupRetrySeconds`), sonra 1 koduyla çıkar ve Docker onu yeniden başlatır (her serviste `restart: unless-stopped`). |
| Drone'un bağlantısı aniden kopuyor | Broker drone'un Last Will mesajını yayınlar; araç hemen `Offline` olarak işaretlenir ve bir `WentOffline` olayı yazılır. |
| Mesaj sırası bozuk geliyor (daha eski `ts`) | Sadece geçmişe kaydedilir; son durumun üzerine yazılmaz. |
| Broker çöküyor | Mosquitto, API oturumu için kuyruktaki mesajlar dahil durumunu 60 s'de bir diske yazar (`autosave_interval`). Bir çökmede en fazla son bir dakikanın kuyruktaki mesajları kaybolur; broker'ı normal şekilde yeniden başlatmak hiçbir şey kaybettirmez. |
| Geçersiz payload veya bilinmeyen araç kodu | Loglanır ve atılır (tekrar denemek hiçbir zaman başarılı olmayacağı için onaylanır). |

`seq` bir araç için asla tekrarlanmamalı. Simülatör her drone'un `seq` değerini milisaniye cinsinden o anki Unix
zamanıyla başlatır; böylece yeniden başlatılan simülatör kayıtlı değerlerin üzerinden devam eder. Gerçek bir cihaz
bir açılış sayacını (boot counter) kalıcı olarak saklar ve `seq = bootCounter << 32 | messageCounter` gönderir.

## Testler

157 backend testi ve 76 mobil test.

- **Backend** (xUnit): entegrasyon testleri. Her çalıştırma Testcontainers ile geçici bir PostgreSQL container'ı
  başlatır ve gerçek API'yi buna bağlı olarak bellekte açar (`WebApplicationFactory`), migration'lar ve seed ile
  birlikte. Realtime testleri bu API'ye gerçek bir SignalR `HubConnection` ile bağlanır; bir smoke test de gerçek bir
  Mosquitto container'ı üzerinden mesaj yayınlar. Testler giriş yapmak yerine JWT'leri doğrudan üretir. 151 test
  Docker ister; kalan 6'sı (imza anahtarı kontrolü, açılıştaki tekrar deneme) düz birim testleridir.
- **Mobil** (Jest): uygulama mantığının ve HTTP ile realtime istemcilerinin birim testleri; ağın ve SignalR
  bağlantısının yerine sahte nesneler kullanılır. Cihaz veya emülatör gerekmez.

### Testler nerede

Backend: [`backend/tests/FleetMonitor.Api.Tests/`](backend/tests/FleetMonitor.Api.Tests/) (157 test), her modül için bir klasör:

- [`Auth/`](backend/tests/FleetMonitor.Api.Tests/Auth/) (30): giriş, hesap kilitleme, rate limit, başarısız giriş yollarının süresi, refresh token'lar, `/me`, placeholder imza anahtarının reddedilmesi.
- [`Admin/`](backend/tests/FleetMonitor.Api.Tests/Admin/) (16): admin endpoint'leri.
- [`Vehicles/`](backend/tests/FleetMonitor.Api.Tests/Vehicles/) (41): araç listesi, detay, track, events ve filolar; 404/403 erişim kuralları ve role göre şekillenen DTO'lar dahil.
- [`Ingest/`](backend/tests/FleetMonitor.Api.Tests/Ingest/) (31): `IngestHandler` kuralları (30) ve gerçek bir Mosquitto container'ı üzerinden smoke test (1).
- [`Realtime/`](backend/tests/FleetMonitor.Api.Tests/Realtime/) (21): SignalR hub grupları (15), offline monitor (5), broadcaster (1).
- [`Infrastructure/`](backend/tests/FleetMonitor.Api.Tests/Infrastructure/) (test içermez): ortak test altyapısı: PostgreSQL container'ı ve bellekte çalışan API, JWT üretimi, seed kullanıcıları, bir SignalR test istemcisi.

Doğrudan klasörde (18): HTTP temelleri (7), loglama (4), veritabanına bağlanırken açılıştaki tekrar deneme (3), health check (2), seed (2).

Mobil (76 test): Jest testleri, test ettikleri kodun yanındaki `__tests__` klasörlerindedir:

- [`mobile/src/api/__tests__/apiClient.test.ts`](mobile/src/api/__tests__/apiClient.test.ts) (3): HTTP istemcisi: bearer token, `ProblemDetails` hataları, ağ hataları.
- [`mobile/src/auth/__tests__/authSession.test.ts`](mobile/src/auth/__tests__/authSession.test.ts) (10): refresh tekilleştirme (paralel 401'ler tek bir refresh'i paylaşır), refresh token rotation, oturumun sonlanması.
- [`mobile/src/config/__tests__/serverUrl.test.ts`](mobile/src/config/__tests__/serverUrl.test.ts) (10): giriş ekranına yazılan sunucu adresinin normalleştirilmesi.
- [`mobile/src/realtime/__tests__/hubAuthFailure.test.ts`](mobile/src/realtime/__tests__/hubAuthFailure.test.ts) (3): hub'ın reddettiği token'dan kurtulma.
- [`mobile/src/realtime/__tests__/realtimeClient.test.ts`](mobile/src/realtime/__tests__/realtimeClient.test.ts) (11): realtime bağlantı döngüsü: `Subscribed` gelince snapshot, yeniden bağlanma backoff'u, durdurma/arka plan.
- [`mobile/src/vehicles/__tests__/format.test.ts`](mobile/src/vehicles/__tests__/format.test.ts) (14): göreli "son görülme", banner metni, saat.
- [`mobile/src/vehicles/__tests__/mapData.test.ts`](mobile/src/vehicles/__tests__/mapData.test.ts) (14): marker renkleri, harita öğeleri, harita sınırları.
- [`mobile/src/vehicles/__tests__/merge.test.ts`](mobile/src/vehicles/__tests__/merge.test.ts) (11): snapshot'ların ve push'ların birleştirilmesi (sıralama, bilinmeyen araç, bağlantı değişikliği).

### Testleri çalıştırma

```sh
dotnet test backend/          # needs Docker running: the tests start a throwaway PostgreSQL container (~30 s)
cd mobile && npm ci && npm test   # Jest, no device needed (~10 s)
```

Tam bir çalıştırma `Passed!  - Failed:     0, Passed:   157` (backend) ve `Tests:       76 passed, 76 total`
(mobil) ile biter. Tek bir backend test sınıfını veya tek bir Jest dosyasını çalıştırmak için:

```sh
dotnet test backend/ --filter "FullyQualifiedName~FleetMonitor.Api.Tests.Realtime.VehicleHubTests"
cd mobile && npm test -- src/vehicles/__tests__/merge.test.ts
```

Başarılı bir çalıştırma şöyle biter:

```text
Passed!  - Failed:     0, Passed:    15, Skipped:     0, Total:    15, Duration: 6 s - FleetMonitor.Api.Tests.dll (net10.0)
```

```text
Test Suites: 1 passed, 1 total
Tests:       11 passed, 11 total
```

### Kapsam

- **Auth**: başarılı ve başarısız giriş, hesap kilitleme, rate limit, başarısız giriş yollarının süresi, refresh
  rotation, iptal edilmiş bir refresh token'ın tekrar kullanılmasının kullanıcının bütün token'larını iptal etmesi.
- **Erişim ve REST**: Ankara viewer'ı bir İstanbul aracı için 404 alır ve sadece Ankara'yı listeler; viewer track ve
  events için 403 alır; viewer JSON'unda tam telemetri alanları yoktur; admin her şeyi görür; admin endpoint'leri.
- **Ingest** (doğrudan `IngestHandler` üzerinde, ayrıca gerçek bir Mosquitto container'ı üzerinden bir smoke test):
  sırası bozuk mesaj sadece geçmişe gider, tekrarlanan `seq` yok sayılır, geçersiz payload reddedilir, bilinmeyen
  araç yok sayılır, durum değişikliği bir olay yazar.
- **Realtime**: bir Ankara viewer'ının bağlantısı hiçbir İstanbul güncellemesi almaz ve sadece özet payload alır;
  bağlantılar token süresi dolunca ve filo değişikliğinden sonra kapanır; offline monitor sessiz bir aracı `Offline`
  yapar ve sonraki mesaj onu geri getirir.
- **Operasyon**: hiçbir parola, token veya token hash'i loglara düşmez; açılıştaki tekrar deneme süresi.

Mobil (Jest): snapshot'lar ve push'lar için `version` ile birleştirme, refresh tekilleştirme (paralel 401'ler tek
bir refresh'i paylaşır), API istemcisi, realtime bağlantı döngüsü (`Subscribed` gelince snapshot, yeniden bağlanma
backoff'u, durdurma/arka plan, hub'ın reddettiği token'dan kurtulma), harita verisi ve biçimlendirme.

Önemli testleri, kodu bilerek bozup testlerin başarısız olduğunu görerek ve sonra kodu geri alarak kontrol ettim. Bütün
hub bağlantılarını `:full` grubuna koymak `Ankara_viewer_receives_nothing_from_Istanbul_and_only_summary_payloads`
testini başarısız yapar. Telemetri insert'ünden `ON CONFLICT (vehicle_id, seq) DO NOTHING` kaldırılınca
`Duplicate_seq_is_ignored` başarısız olur. Her mesajı daha yeni saymak
`Out_of_order_message_is_stored_in_history_but_does_not_overwrite_the_state` testini ve geç gelen mesajlarla ilgili
iki testi daha başarısız yapar. Uygulamada birleştirmenin eşit `version`'ı kabul etmesi "ignores an older or equal
version and returns the same object" testini başarısız yapar.

### Sık karşılaşılan hatalar

- **Docker çalışmıyor**: backend testleri şu hatayla başarısız olur:
  `Docker is either not running or misconfigured. Please ensure that Docker is running and that the endpoint is properly configured.`
  Docker Desktop'ı (veya Docker daemon'ını) başlatıp testleri tekrar çalıştırın.
- **İlk çalıştırma yavaş**: Testcontainers `postgres:17` (diskte yaklaşık 0,7 GB), `eclipse-mosquitto:2.1.4-alpine`
  ve `testcontainers/ryuk` imajlarını bir kez indirir; sonraki çalıştırmalar bunları yeniden kullanır. İnternet
  erişimi ve Docker için boş disk alanı gerekir. İmajları önceden indirmek için:

```sh
docker pull postgres:17 && docker pull eclipse-mosquitto:2.1.4-alpine
```

## API'yi Docker dışında çalıştırarak backend geliştirme

```sh
docker compose up -d postgres mosquitto
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=fleetmonitor;Username=fleetmonitor;Password=$(grep '^POSTGRES_PASSWORD=' .env | cut -d= -f2-)"
export Jwt__SigningKey="local-dev-signing-key-at-least-32-characters" Seed__Enabled=true
dotnet run --project backend/src/FleetMonitor.Api

# New migration. The connection string only has to be set; port 1 makes sure EF cannot reach a real database.
dotnet tool restore
ConnectionStrings__Postgres="Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x" \
  dotnet ef migrations add <Name> --project backend/src/FleetMonitor.Api --output-dir Infrastructure/Persistence/Migrations
```

## Loglar

```sh
docker compose logs -f api
```

Development dışında API her satıra bir JSON nesnesi yazar (yerleşik JSON console formatter) ve scope'larını da
ekler: bir HTTP isteğinin her satırı `TraceId` taşır (istemcilere `X-Trace-Id` header'ı olarak da döner), bir MQTT
mesajı işlenirken yazılan her satır da `VehicleCode` taşır. Development'ta okunabilir metin formatı kullanılır.
Parolalar, access token'lar, refresh token'lar ve token hash'leri asla loglanmaz; bunu bir test kontrol ediyor.

## Seed kullanıcıları (sadece demo, `Seed__Enabled=true`)

Hepsinin parolası: `Demo123!`

| E-posta | Rol | Filolar |
| --- | --- | --- |
| `admin@demo.local` | Admin | hepsi (Admin her filoyu görür) |
| `operator.ist@demo.local` | Operator | Istanbul |
| `viewer.ank@demo.local` | Viewer | Ankara |
| `operator.all@demo.local` | Operator | Istanbul, Ankara |

Filolar `Istanbul` ve `Ankara`; drone'lar `DRN-IST-01..03` ve `DRN-ANK-01..03`.

## Kimlik doğrulama

```sh
curl -s -X POST http://localhost:8080/api/auth/login -H 'content-type: application/json' \
  -d '{"email":"operator.ist@demo.local","password":"Demo123!"}'
# -> { accessToken, refreshToken, expiresIn: 900, user: { id, email, displayName, role } }

curl -s http://localhost:8080/api/me -H "authorization: Bearer <accessToken>"
```

| Endpoint | Notlar |
| --- | --- |
| `POST /api/auth/login` | Bilinmeyen e-posta, yanlış parola ve kilitli hesap için aynı mesajla 401. 5 başarısız denemeden sonra hesap 5 dk kilitlenir. **Rate limit: istemci IP'si başına dakikada 10 istek**, sonrasında `Retry-After` ile `429`. |
| `POST /api/auth/refresh` | `{refreshToken}`. Yeni bir token çifti döner; eski refresh token iptal edilir. Daha önce kullanılmış bir token gönderilirse o kullanıcının **bütün** refresh token'ları iptal edilir (bütün cihazlarda tekrar giriş gerekir). |
| `POST /api/auth/logout` | Bearer token + `{refreshToken}`. O refresh token'ı iptal eder. Her zaman `204`. |
| `GET /api/me` | Kullanıcı, rol ve görünür filolar; her istekte veritabanından okunur. |

Yetkilendirmeye backend'deki Access modülü, **veritabanındaki** rol ve filo atamalarına bakarak karar verir; JWT'deki
`role` claim'i sadece bilgi amaçlıdır.

**Rate limit uyarısı (Docker NAT):** limit, API'nin gördüğü istemci IP'si başınadır. Docker Desktop'ın port
yönlendirmesi yüzünden farklı telefonlardan gelen istekler aynı iç IP'den geliyormuş gibi görünebilir ve tek bir
limiti paylaşabilir. Reverse proxy arkasındaki gerçek bir kurulumda proxy'nin `X-Forwarded-For` header'ına güvenmek
gerekir (burada yapılmadı).

## REST API

Bütün endpoint'ler `Authorization: Bearer <accessToken>` ister. Hatalar `application/problem+json` olarak döner.

| Endpoint | Viewer | Operator | Admin | Notlar |
| --- | --- | --- | --- | --- |
| `GET /api/fleets` | kendi filoları | kendi filoları | hepsi | `[{id, name}]` |
| `GET /api/vehicles?fleetId=&status=&connectivity=` | özet | tam | tam, bütün filolar | Koda göre sıralı. Bilinmeyen/görünmeyen `fleetId` için `[]`. Hatalı `status`/`connectivity` için 400. |
| `GET /api/vehicles/{id}` | özet | tam | tam | Araç yoksa **veya** görünür değilse 404 (gövdeler aynı). |
| `GET /api/vehicles/{id}/track?from=&to=` | 403 | ✓ | ✓ | ISO 8601. Varsayılan: son 60 dk. En fazla 24 saatlik aralık (fazlası 400). En fazla 5.000 nokta; daha fazlası varsa **en yeni** 5.000 nokta, artan sırada, `truncated: true`. |
| `GET /api/vehicles/{id}/events?limit=` | 403 | ✓ | ✓ | En yeniden eskiye. `limit` 1–200, varsayılan 50. `occurredAt`, `StatusChanged` için araç zamanı, `CameOnline`/`WentOffline` için sunucu zamanıdır; `receivedAt` her zaman sunucu zamanıdır. |
| `GET /api/admin/users` | 403 | 403 | ✓ | Rolleri, atanmış filoları ve `lockedOut` bilgisiyle kullanıcılar. |
| `PUT /api/admin/users/{id}/fleets` | 403 | 403 | ✓ | `{fleetIds: [...]}` atamaların yerine geçer; kullanıcının bir sonraki isteğinde geçerli olur. |
| `POST /api/admin/vehicles` | 403 | 403 | ✓ | `{code, name, fleetId}`. Kod `^[A-Z0-9-]{3,32}$` (MQTT topic'lerinde kullanılır). Kod zaten varsa 409. Araç `Offline` ve verisiz başlar. |

Tek bir araç için sıra şöyle: görünür değilse **404**, görünür ama rol yetmiyorsa **403**.

- **Özet** (Viewer): `id, code, name, type, fleetId, fleetName, status, connectivity, lat, lon, batteryPct, lastSeenAt, lastTelemetryAt, version`
- **Tam** (Operator, Admin): özet + `altitudeM, speedMps, headingDeg, extra`. Bir Viewer'ın JSON'unda bu anahtarlar hiç yoktur.
- `version`, aracın durumundaki her değişiklikte artar (telemetri, Last Will, offline monitor). İstemciler her araç için gördükleri en yüksek version'ı saklar ve ister REST'ten ister SignalR'dan gelsin, daha eskisini yok sayar.
- Bir aracın ilk telemetrisinden önce `status`, `lat`, `lon`, `batteryPct`, `lastSeenAt`, `lastTelemetryAt` değerleri `null` olur.

## Realtime (SignalR)

Hub: `ws://<host>:8080/hubs/vehicles` (negotiate adımıyla veya onsuz; Android uygulaması doğrudan WebSocket ile
bağlanır). Kimlik doğrulama için access token `access_token` query string'inde gönderilir (istemcilerde
`accessTokenFactory`); bu sadece `/hubs/*` için kabul edilir, REST `Authorization` header'ı ister.

| Sunucu → istemci | Payload | Ne zaman |
| --- | --- | --- |
| `Subscribed` | `{fleets: [{id, name}], shape: "summary" \| "full"}` | Bir kez, sunucu bağlantıyı gruplarına ekledikten sonra |
| `VehicleUpdated` | REST'teki araç DTO'sunun aynısı: Viewer'lara özet, Operator/Admin'lere tam | Daha yeni telemetri uygulandığında |
| `ConnectivityChanged` | `{vehicleId, connectivity, lastSeenAt, version}` | Last Will, offline monitor veya eski bir mesajla tekrar online olan bir araç |

- **Grupları sunucu belirler** (`fleet:{id}:summary` / `fleet:{id}:full`); veritabanından, Access modülü üzerinden.
  Hub'da istemcinin çağırabileceği bir metot yok.
- **Erişim değişiklikleri hemen geçerli olur**: bir admin kullanıcının filolarını değiştirince, o kullanıcının açık
  bağlantılarını sunucu kapatır; istemci yeniden bağlanır ve yeni gruplarına girer.
- **Token süresi**: access token'ın süresi dolunca (15 dk) bağlantı kapanır; istemci yeni bir token'la yeniden
  bağlanır.
- **Offline tespiti**: Last Will gelince hemen; ayrıca 10 s'de bir çalışıp 60 s'den uzun süredir sessiz olan araçları
  `Offline` yapan bir arka plan kontrolüyle (`Realtime__OfflineCheckIntervalSeconds`, `Realtime__OfflineAfterSeconds`).
- Yayın (broadcast) kendi kuyruğunda çalışır, yani yavaş istemciler ingest'i asla yavaşlatmaz. Her gönderim, okumayı
  bırakmış bir istemciyi en fazla 2 s bekler, sonra devam eder. Kaçırılan bir güncelleme tekrar gönderilmez;
  istemciler her (yeniden) bağlantıda REST snapshot'ını çeker ve sonra güncellemeleri uygular.

## Mobil uygulama

Bare React Native 0.87 (TypeScript, New Architecture), sadece Android. Kod: [`mobile/`](mobile/).

**İndirme:** [FleetMonitor-v1.0.apk](https://github.com/EcrinAvci/Fleet/releases/download/v1.0/FleetMonitor-v1.0.apk) (yaklaşık 67 MB), [v1.0 release](https://github.com/EcrinAvci/Fleet/releases/tag/v1.0) sayfasında. Aşağıda
anlatıldığı gibi kurun (`adb install -r FleetMonitor-v1.0.apk` veya dosyayı telefonda açarak) ya da kendiniz derleyin.

Özellikler: giriş (sunucu URL'si, e-posta, parola) ve refresh token rotation; Map, Vehicles ve Profile
sekmeleri; araç detayı; SignalR ile canlı güncellemeler ve bağlantı banner'ı (`Live` / `Reconnecting…` /
`Offline – data from 2 min ago`). Canlı bağlantı sadece uygulama ön plandayken çalışır; uygulamaya geri dönünce
yeniden bağlanır ve snapshot'ı tekrar yükler.

### Telefonu API'ye bağlama

Telefonun, `docker compose` çalıştıran laptop'a ulaşabilmesi gerekir:

1. Telefon ve laptop aynı Wi-Fi ağında olmalı.
2. Laptop'un LAN IP'sini bulun: macOS'ta `ipconfig getifaddr en0`, Linux'ta `hostname -I`, Windows'ta `ipconfig` (IPv4 adresi).
3. Telefonun tarayıcısından kontrol edin: `http://<LAN-IP>:8080/api/health` adresi `Healthy` göstermeli.
   Göstermiyorsa laptop'un güvenlik duvarında Docker'a gelen bağlantılara izin verin.
4. Uygulamada sunucu olarak `<LAN-IP>:8080` girin (uygulama bunu hatırlar).

Uygulama LAN'da düz HTTP kullanır (`network_security_config.xml` her host için cleartext'e izin verir). Bu sadece
yerel demo içindir: token'lar Wi-Fi üzerinden şifrelenmeden gider.

### Derleme ve çalıştırma

Gereksinimler: Node 22 LTS, JDK 17, Android SDK (`ANDROID_HOME` tanımlı olmalı; eksik platformları/NDK'yı Gradle indirir).

```sh
cd mobile
npm ci
npm test

# Standalone APK (JavaScript bundled, signed with the debug keystore; installs on any phone):
cd android && ./gradlew assembleRelease
adb install -r app/build/outputs/apk/release/app-release.apk

# Or development mode with live reload (phone connected via USB, USB debugging on):
npm start            # terminal 1: Metro
npm run android      # terminal 2
```

APK, `arm64-v8a` (bütün güncel telefonlar, Apple Silicon üzerindeki emülatörler) ve `x86_64` (Intel/AMD üzerindeki
emülatörler) içerir ve yaklaşık **67 MB**'tır. Sadece telefonlar için bir build yaklaşık 39 MB: `./gradlew assembleRelease -PreactNativeArchitectures=arm64-v8a`.

Emülatörde sunucu adresi `10.0.2.2:8080`'dir (emülatörde host makineyi gösteren adres).

## Bilinen sınırlamalar

- **Katı refresh token tekrar kullanım tespiti, bir kullanıcının her yerde oturumunu kapatabilir.** Backend, yenilenmiş
  (rotate edilmiş) bir refresh token'ın ikinci kez kullanılmasını hırsızlık sayar ve o kullanıcının bütün
  token'larını iptal eder. Bu katılığın bedeli: sunucu token'ı yeniledikten sonra ama yeni token Keychain'e
  kaydedilmeden önce uygulama kapanırsa, bir sonraki açılışta eski token gönderilir ve o kullanıcının bütün oturumları
  sonlanır (tekrar giriş yapması yeterli). Bu aralık birkaç milisaniye. Önceki token'a bir tolerans süresi tanımak bu
  açığı kapatırdı ama hırsızlık tespitini zayıflatırdı; ben katı olanı seçtim.
- **Detay ekranındaki rota sadece ekran açıkken uzar.** Bir kez yüklenir (son 60 dakika), sonra her canlı konumla
  5.000 noktaya kadar (API'nin sınırı) uzatılır; ekran kapalıyken gelen konumlar bir sonraki yüklemede gelir.
- **Rol değişikliğinden sonra, aracın bir sonraki güncellemesine kadar eski payload yapısı kalır** (birleştirme kuralı
  sadece daha yüksek bir `version` kabul eder). Pratikte yaklaşık bir saniye sonra gelen telemetri bunu düzeltir.

## Sorun giderme

- **`Bind for 0.0.0.0:5432 failed: port is already allocated`**: host'ta başka bir Postgres çalışıyor.
  `.env` içinde `POSTGRES_HOST_PORT=5433` (veya boş başka bir port) ayarlayın. Aynısı `MQTT_HOST_PORT` ve `API_PORT` için de geçerli.
- **`required variable ... is missing a value`**: `.env` yok veya eksik. `./setup.sh` çalıştırın.
- **İlk açılışta `Failed executing DbCommand ... FROM "__EFMigrationsHistory"`**: zararsız. EF, migration geçmişi
  tablosunu daha oluşmadan kontrol eder, sonra tabloyu oluşturur ve migration'ları uygular.
- **`Storing keys in a directory '/home/app/.aspnet/DataProtection-Keys' ...` uyarısı**: burada zararsız; API cookie
  veya başka bir data-protection özelliği kullanmıyor.
- **`/api/health` `Degraded` diyor**: API Mosquitto'ya bağlı değil. `docker compose logs mosquitto api` çıktısına
  bakın ve `.env` içindeki `MQTT_BACKEND_USERNAME` / `MQTT_BACKEND_PASSWORD` değerlerinin eşleştiğini kontrol edin.
- **Telemetri gelmiyor**: `docker compose logs simulator` altı tane "connected" satırı göstermeli; `docker compose logs api`
  doğrulamadan geçemeyen her mesaj için nedeniyle birlikte `Rejected message ...` gösterir.
- **API açılışta `Invalid configuration, exiting: ...` ile kapanıyor**: mesaj ayarın adını söyler.
  `Jwt:SigningKey is still the placeholder from .env.example` için `./setup.sh` ve `docker compose up -d api`
  çalıştırın; eksik veya kısa bir anahtar için `Jwt__SigningKey` değerini en az 32 karakter yapın.
- **API `Database initialization failed` ile sürekli yeniden başlıyor**: PostgreSQL 60 s içinde erişilebilir olmadı.
  `docker compose ps` / `docker compose logs postgres` çıktısına bakın (sık görülen bir neden: dolu disk).
- **API `password authentication failed for user "fleetmonitor"` logluyor**: `postgres-data` volume'ü başka bir
  `POSTGRES_PASSWORD` ile oluşturulmuş; örneğin `.env` silinip `./setup.sh` ile yeniden oluşturulmuş. Eski parolayı
  `.env` dosyasına geri yazın veya boş bir veritabanıyla başlayın: `docker compose down -v` (bütün verileri siler).
- **Uygulama: "Cannot reach the server"**: telefonun tarayıcısında `http://<LAN-IP>:8080/api/health` adresini açın.
  Açılmıyorsa telefon başka bir ağdadır, IP değişmiştir veya laptop'un güvenlik duvarı Docker'ı engelliyordur.
  Emülatörde `10.0.2.2:8080` kullanın.
- **Uygulama banner'ı `Reconnecting…` / `Offline` durumunda kalıyor** ama REST çalışıyor: `/hubs/vehicles`
  WebSocket bağlantısı engelleniyor (bazı proxy'ler ve misafir Wi-Fi ağları bunu yapar). Uygulama ön planda olduğu
  sürece denemeye devam eder.
- **Uygulama: "Your session has ended"**: refresh token reddedildi (7 gün dolduğu için süresi bitti, iptal edildi veya
  iki kez kullanıldı). Tekrar giriş yapın.
- **`adb install`, `INSTALL_FAILED_UPDATE_INCOMPATIBLE` hatası veriyor**: başka bir anahtarla imzalanmış bir APK kurulu.
  Önce onu kaldırın (`adb uninstall com.fleetmonitor`).

## Yapay zekâ kullanımı

Bu proje [Claude Code](https://claude.com/claude-code) ile, gereksinimleri ve teknik kararları içeren
[CLAUDE.md](CLAUDE.md) dosyasından yola çıkılarak faz faz geliştirildi. Her fazı, bir sonrakine geçmeden önce ben
inceledim, test ettim ve onayladım. CLAUDE.md şeffaflık için depoda tutuluyor.
