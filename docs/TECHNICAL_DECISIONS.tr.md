# Teknik Kararlar

English: [TECHNICAL_DECISIONS.md](TECHNICAL_DECISIONS.md)

## 1. Geliştirmeye başlamadan önce neleri netleştirmek isterdim?

Tasarımı en çok bu sorular etkiliyor. Cevaplarına ulaşamadığım için her biri için bir varsayımda bulundum (bkz. 2. bölüm). Bunu yaparken sonradan değiştirmesi daha kolay olan seçeneği tercih ettim.

1. **Erişim modeli.** Erişim sadece role göre mi sınırlı, yoksa filo, bölge ya da müşteriye göre de mi? Bu, her sorgunun ve her canlı güncellemenin sadece endpoint bazında değil, veri bazında da filtrelenmesi gerekip gerekmediğini belirliyor.
2. **Araç entegrasyonu.** Araçlar veriyi nasıl gönderiyor (protokol, kimlik doğrulama, mesaj formatı) ve hangi telemetri alanları var?
3. **Ölçek.** Kaç araç var ve her biri ne sıklıkla veri gönderiyor? Bu, tek bir backend instance'ı ve PostgreSQL'in yeterli olup olmadığını belirliyor.
4. **Durumlar ve "offline".** Hangi operasyonel durumlar var ve bir araç ne kadar süre sessiz kalınca offline sayılmalı?
5. **Kapsam.** Uygulama sadece izleme için mi, yoksa araçlara komut da gönderecek mi?
6. **Geçmiş.** "Geçmiş aktivite" neyi kapsıyor ve ne kadar süre saklanmalı?
7. **Yönetim.** Kullanıcıları ve araçları kim oluşturuyor, filolara kim atıyor? Uygulamada bunun için ekranlar gerekiyor mu?

## 2. Hangi varsayımlarda bulundum ve neden?

| Varsayım | Neden |
| --- | --- |
| Erişim rol ve filoya göre belirleniyor. Viewer durum, konum ve bataryayı görür; Operator buna ek olarak tam telemetriyi, rotayı ve olay geçmişini görür; Admin tüm filolarda her şeyi görür. | Daha sıkı olan model bu. Filo kısıtlamasını sonradan kaldırmak kolay, ama sadece role dayalı bir tasarıma sonradan eklemek her sorguyu etkilerdi. |
| Araçlar drone. MQTT üzerinden (QoS 1) araç başına bir sıra numarasıyla JSON gönderiyorlar ve bağlantı koptuğunda Last Will mesajı kullanıyorlar. Gerçek araçların yerine bir simülatör çalışıyor. | MQTT, kararsız ağlardaki araçlar için yaygın kullanılan protokol. Başka bir protokol gerekirse sadece ingest modülü değişir. |
| Telemetri alanları kısmen biliniyor. Bilinen alanlar ayrı kolonlarda, geri kalanı bir `JSONB` kolonunda tutuluyor. | Yeni alanlar migration gerektirmeden eklenebiliyor. |
| En fazla yaklaşık 100 araç var ve her biri 1-5 saniyede bir veri gönderiyor. Tek bir backend instance'ı çalışıyor. | Bu yük, ek bir altyapı olmadan tek bir ASP.NET Core süreci ve PostgreSQL ile karşılanabiliyor. |
| Durumlar: Active, Idle, Charging, Fault ve Maintenance. "Offline" bunlardan ayrı tutuluyor ve backend tarafından belirleniyor: Last Will mesajı gelirse ya da 60 saniye boyunca mesaj gelmezse. | Bağlantısı kopan bir araç bunu kendisi bildiremez. |
| Mesajlar tekrar edebilir, geç gelebilir ya da sırası karışabilir. | QoS 1 mesajları yeniden gönderir ve araçlar yeniden bağlandığında biriktirdikleri veriyi tekrar yollar. |
| Sadece izleme var, araçlara komut gönderilmiyor. | Ödev sadece görüntüleme ve izlemeden bahsediyor. |
| Aktivite geçmişi konum rotası ile durum ve bağlantı olaylarından oluşuyor ve 30 gün saklanıyor (temizleme job'ı henüz yazılmadı, bkz. 4. bölüm). | Yakın zamandaki aktiviteyi incelemek için yeterli ve veri sınırsız büyümüyor. |
| Kullanıcılar, araçlar ve filo atamaları seed verisi ve sadece admin'in erişebildiği API endpoint'leriyle yönetiliyor. Admin ekranları yok. | Ödev, araçları izleyen operasyon ekibine odaklanıyor. |
| Uygulama Android'de, backend ile aynı ağda çalışıyor. Sunucu adresi giriş ekranında giriliyor. | Demo ortamına uygun. APK'nın içine sabit bir adres gömülmüyor. |

## 3. Çözümün ana bileşenleri neler ve neden bu şekilde yapılandırdım?

Sistem, .NET 10 üzerinde modüler monolit olarak yapılandırılmış tek bir ASP.NET Core backend'den oluşuyor. Araçlar backend'e MQTT ile, mobil uygulama REST ve SignalR ile bağlanıyor. Tek veri deposu PostgreSQL. `./setup.sh` bir kez çalıştırıldıktan sonra, uygulama dışındaki her şey `docker compose up` ile ayağa kalkıyor.

![Sistem mimarisi](architecture.png)

Tüm backend modülleri PostgreSQL'e okuyup yazıyor. REST istekleri de SignalR ile gönderilen canlı güncellemeler de aynı filo ve rol kontrolünden geçiyor.

### Ana kararlar

- **Mikroservis değil, modüler monolit.** Domain sınırları henüz belli değil, ölçek küçük ve ekip tek kişi. Bu durumda erken bölmek, yanlış yerden bölme riski taşıyor. Modüller (Auth, Access, Vehicles, Admin, Ingest, Realtime) aynı süreç içinde arayüzler üzerinden haberleşiyor ve gerekirse sonradan ayrı servislere çıkarılabilir.
- **Her bağlantı için uygun protokol.** Araçlar için MQTT, uygulama için REST ve SignalR. Uygulama önce REST'ten güncel durumun anlık görüntüsünü (snapshot) alıyor, sonra SignalR'dan gelen güncellemeleri üzerine uyguluyor.
- **Yetkilendirme tek bir yerde.** Access modülü rolü ve filoları her istekte veritabanından okuyor, böylece yapılan bir değişiklik anında geçerli oluyor. JWT içindeki rol sadece bilgi amaçlı. REST ve SignalR hub'ı aynı modülü kullanıyor. Kullanıcının göremediği bir araç için 404 dönüyor ve bu cevap, hiç var olmayan bir araç için dönenle birebir aynı. Görünür bir araçta rolü yetmeyen bir işlem için 403 dönüyor. Viewer'a ve tam yetkili kullanıcılara dönen cevaplar ayrı tipler, bu yüzden Viewer'ın aldığı JSON'da kısıtlı alanlar canlı güncellemeler dahil hiç bulunmuyor. Admin bir kullanıcının filolarını değiştirdiğinde, sunucu o kullanıcının açık bağlantılarını kapatıyor.
- **Keycloak yerine kendi giriş sistemi.** ASP.NET Core Identity kullanılıyor. Access token'lar 15 dakika geçerli; refresh token'lar veritabanında hash'lenmiş olarak saklanıyor ve her kullanımda yenisiyle değiştiriliyor. Eski bir refresh token tekrar kullanılırsa, kullanıcının tüm oturumları sonlandırılıyor. Keycloak sadece giriş ve rolleri karşılayacaktı. Bunun bedeli mobilde OIDC akışı, ek bir container ve daha zor yazılan testler olurdu. Token'lar standart JWT Bearer middleware'i ile doğrulanıyor, bu yüzden harici bir kimlik sağlayıcıya geçmek sadece bir ayar değişikliği.
- **Sadece PostgreSQL.** İlişkisel tablolar ve `JSONB`, hem bilinen hem de bilinmeyen telemetri alanlarını karşılıyor. Bu ölçekte ayrı bir zaman serisi veritabanına gerek yok.
- **.NET 10.** Güncel uzun süreli destek (LTS) sürümü. .NET 11 kısa süreli destek sürümü.

### Veri tutarlılığı

- **Tekrar eden mesajlar:** Araç ve sıra numarası üzerinde unique index var. Simülatör sıra numarasını o anki zamandan başlatıyor, bu yüzden yeniden başlatıldığında daha önce kullanılmış numaraları tekrar kullanmıyor.
- **Sıralama:** Güncel durum, aracın zamanına göre sadece ileri gidiyor. Geç gelen mesajlar sadece geçmişe kaydediliyor.
- **Backend kapalıyken veri kaybı yok:** Backend'in MQTT oturumu kalıcı ve her mesaj ancak veritabanına yazıldıktan sonra onaylanıyor. Böylece broker biriken mesajları saklayıp tekrar gönderiyor. API 30 saniye durdurularak doğrulandı: kaçırılan bütün mesajlar kaydedildi ve hiçbir aracın durumu geriye gitmedi.
- **Snapshot ve canlı güncelleme çakışması:** Her aracın durumunda, her değişiklikte artan bir versiyon numarası var. Uygulama bir snapshot'ı ya da canlı güncellemeyi sadece versiyonu daha yeniyse uyguluyor. Böylece eski bir snapshot, daha yeni bir güncellemeyi geri alamıyor.
- **Olay zamanları:** Durum değişikliklerinde aracın zamanı, bağlantı değişikliklerinde sunucunun zamanı kullanılıyor. Her olayda ayrıca sunucunun olayı ne zaman aldığı da kaydediliyor.

### Bağlantı kopmaları

- **Aracın bağlantısı koparsa:** Last Will mesajı aracı anında offline olarak işaretliyor. Bağlı kalıp 60 saniye boyunca hiç veri göndermeyen araçları ise bir arka plan görevi yakalıyor.
- **Broker kapalıysa:** Backend artan bekleme süreleriyle yeniden bağlanmayı deniyor ve bağlanınca tekrar abone oluyor. Bu sırada health endpoint'i "Degraded" durumunu bildiriyor.
- **Açılışta veritabanı kapalıysa:** Backend 60 saniyeye kadar tekrar deniyor, sonra kapanıyor ve Docker onu yeniden başlatıyor. Bunu gerçek bir hata sayesinde buldum: Container'da PID 1 olarak çalışan süreç çöktüğünde kapanmak yerine %100 CPU kullanarak takılı kalıyordu, bu yüzden hiç yeniden başlatılmıyordu. .NET servislerine bir init süreci ve tüm servislere bir restart policy eklenerek düzeltildi.
- **Uygulama:** Otomatik olarak yeniden bağlanıyor (denemeler arası en fazla 10 saniye). Her yeniden bağlanmadan sonra ve arka plandan döndüğünde veriyi eşitliyor. Verinin ne kadar eski olduğunu gösteren bir banner var. Yeniden bağlanma sürekli başarısız olursa oturumu kontrol ediyor ve oturum geçersizse kullanıcıyı çıkışa yönlendiriyor.
- **Yavaş istemciler:** Her canlı güncellemenin gönderimi için 2 saniyelik bir zaman aşımı var. Böylece tek bir kötü bağlantı diğer herkesi bekletmiyor.

### Güvenlik

- **Ortak gizli bilgi yok:** Yeni bir kurulumda `setup.sh` rastgele bir imzalama anahtarı ile rastgele veritabanı ve broker şifreleri üretiyor. API, örnek dosyadaki anahtarla başlatılırsa açılmayı reddediyor.
- **Giriş güvenliği:** Girişte IP başına istek sınırı var ve 5 başarısız denemeden sonra hesap kilitleniyor. Başarısız her giriş denemesi aynı sürede cevaplanıyor, böylece cevap süresine bakarak hangi e-postaların kayıtlı olduğu anlaşılamıyor.
- **Ağ:** Broker anonim bağlantıları kabul etmiyor. Veritabanına ve broker'a sadece sunucunun kendisinden erişilebiliyor.
- **Loglar:** Yapılandırılmış JSON formatında. Her istekte istemciye de dönen bir trace id var. Bir test, loglarda hiçbir şifre, token ya da token hash'inin görünmediğini kontrol ediyor.

### Nasıl doğrulandı?

- Testcontainers içinde gerçek PostgreSQL ve Mosquitto'ya karşı çalışan 157 backend testi ve 76 mobil birim testi var. Kritik testler, kod bilerek bozulup testin gerçekten başarısız olduğu görülerek kontrol edildi.
- Elle yapılan kontroller: API ve broker kesintileri, Docker'ın tamamen yeniden başlatılması, README takip edilerek temiz bir klondan kurulum ve uygulamanın gerçek bir Android telefonda iki farklı kullanıcıyla yan yana test edilmesi.

## 4. Neleri bilerek dışarıda bıraktım ya da basitleştirdim?

Kapsamı izlemeyle sınırlı tuttum. Yarım kalmış özellikler eklemek yerine bu kısmı sağlam yapmayı tercih ettim.

| Dışarıda bırakılan ya da basitleştirilen | Neden | Daha fazla zaman olsaydı |
| --- | --- | --- |
| Araçlara komut gönderme | Ödev sadece izleme istiyor. | Onay adımları, araçtan teslim onayı, denetim kaydı ve ayrı bir yetkisi olan bağımsız bir komut akışı. |
| Admin ekranları, kullanıcı oluşturma, araç düzenleme ve silme | Araçları izlemek için gerekli değil. Admin; kullanıcıları listeleyebiliyor, filo atamalarını değiştirebiliyor ve API üzerinden yeni araç ekleyebiliyor. | Geri kalanlar için endpoint'ler ve açık uygulamaların güncellenmesi için bir "araç kaldırıldı" bildirimi. |
| Veri saklama süresi | Telemetri ve süresi dolmuş refresh token'lar hiç silinmiyor. | 30 günlük sınırı uygulayan ve eski rotaları seyrelten günlük bir arka plan görevi. |
| Araç başına MQTT hesabı ve TLS | Broker zaten backend'in sadece okumasına, simülatörün sadece yazmasına izin veriyor. Ama tüm araçlar tek bir hesabı paylaşıyor. | Her araç için ayrı bir hesap, sadece kendi topic'ine yazma izni ve TLS. |
| HTTPS | Demo yerel ağda çalışıyor. Android uygulaması bunun için şifresiz HTTP'ye izin veriyor. | Reverse proxy üzerinden TLS ve uygulamada şifresiz HTTP'nin kapatılması. |
| Birden fazla backend instance'ı | Varsayılan yük için tek instance yeterli. MQTT client id'si ve açık bağlantıların kaydı instance'a özel. | MQTT shared subscription'ları ve SignalR için bir Redis backplane. |
| Uyarılar, telefonda çevrimdışı veri, iOS | Ödevde yok. Sadece Android derlendi ve test edildi. | Düşük batarya ya da arıza gibi kurallar ve push bildirimleri; yerel önbellek; aynı kodun iOS sürümü. |

### Bilinen kısıtlar

- **Refresh token'ların tekrar kullanımını katı şekilde tespit etme.** Bir refresh cevabı ağda kaybolursa ya da uygulama, sunucu token'ı yeniledikten sonra ama telefon yenisini kaydetmeden önce kapanırsa, sonraki yenileme isteği tekrar kullanım gibi görünür ve o kullanıcının tüm oturumları sonlanır. Burada kullanıcı rahatlığı yerine güvenliği seçtim. Uygulama, tüm istekler için tek bir yenileme işlemini paylaşıyor, böylece normal kullanımda bu durum hiç oluşmuyor.
- **Broker çökmesi.** Mosquitto kuyruğunu her 60 saniyede bir diske kaydediyor. Bu yüzden bir çökmede kuyruktaki en fazla yaklaşık bir dakikalık mesaj kaybolabilir.
- **İlk kurulum.** Backend broker'a hiç bağlanmadan önce gönderilen telemetri kaybolur, çünkü o sırada backend'in oturumu henüz yok.
- **Rol değişiklikleri.** Rol değiştirmek ya da kullanıcı silmek için endpoint yok. Bu işlemler veritabanında yapılırsa REST bir sonraki istekte bunları uygular. Ama açık bir canlı bağlantı, yeniden bağlanana ya da access token'ının süresi dolana (15 dakika) kadar eski gruplarında kalır.
- **IP başına giriş sınırı.** Docker'ın ağ adres çevirisi (NAT) yüzünden tüm istemciler aynı adresten geliyormuş gibi görünebilir ve aynı sınırı paylaşabilir.
