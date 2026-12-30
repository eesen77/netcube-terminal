# Netcube Term

![Netcube Term](branding/logo-siyah.png)

Windows için küçük, sekmeli bağlantı yöneticisi. Oturumlar klasörlerde durur, her şey ana parolayla şifrelenir.

**[Son sürümü indirin](https://github.com/eesen77/netcube-terminal/releases/latest)**: zip'i açıp `NetcubeTerm.exe` dosyasını çalıştırın, kurulum yok. Exe henüz dijital imzalı olmadığı için Windows SmartScreen uyarı gösterebilir.

**[English README](README.en.md)**

> **NetCube Intent artık burada.** Daha önce [ayrı bir proje](https://github.com/eesen77/netcube-intent) olan değişiklik planlama ve yapılandırma denetimi aracı, 1.3 sürümünden beri Netcube Term'in içindedir (Araçlar > Değişiklik planlama ve denetim) ve yalnızca burada geliştirilir.

**[Kullanım kılavuzu (PDF)](docs/NetcubeTerm-Kullanim-Kilavuzu.pdf)**

## Özellikler

- **Oturum türleri:** SSH, SFTP, SCP, Telnet, ham TCP, seri port, RDP ve VNC (sekme içinde), yerel kabuk (PowerShell, cmd, WSL), web tarayıcı
- **Yapılandırma yedeği:** seçilen switch, router ve güvenlik duvarlarının yapılandırmasını SSH ya da Telnet ile toplu alır, şifreli saklar, yalnızca değişen sürümü ekler ve iki sürüm arasındaki farkı renkli gösterir (Cisco, Aruba, Huawei, Comware, FortiGate, Juniper, MikroTik ya da kendi komutunuz)
- **Yapılandırma denetimi:** alınmış yedeği cihaza bağlanmadan inceler; güvenlik puanı, öncelikli bulgular ve düzeltme komutları verir (Cisco IOS ve IOS-XE, Aruba CX, ProCurve / ArubaOS-Switch, Huawei VRP)
- **Değişiklik planlama:** isteğinizi düz cümleyle yazarsınız; cihaz başına komut, doğrulama, geri alma, fark ve risk değerlendirmesi hazırlar. Routing/VXLAN, 802.1X, kablolama, hardening, kampüs ve WAN/VPN modülleri vardır. Catalyst 2960-X/XR, Catalyst 1000 ve ProCurve 2530–5400R gibi eski modelleri de tanır. **Hiçbir şeyi cihaza göndermez**; çıktılar taslaktır, model ve sürümünüze göre doğrulayın
- **Uygulama kılavuzu:** planı; hazırlık listesi, doldurulacak değerler, her adımın açıklaması ve komutları, doğrulama ve geri dönüşle tek bir belgeye (HTML) çevirir. Belgeyi ağdan sorumlu kişiye verirsiniz, komutları o uygular
- **Günlük yedek:** işaretlediğiniz cihazların yapılandırması program açıkken her gün alınır; değişen ya da alınamayan cihaz varsa bildirilir
- **Klasörden devralma:** kullanıcı adı, parola, enable parolası, etki alanı ve atlama sunucusu klasöre bir kez yazılır, alttaki oturumlar kullanır
- **Otomatik kilit:** boşta kalınca, Windows kilitlenince ya da Ctrl+Shift+L ile; bağlantılar sürer, ekran ana parolayla açılır
- **Atlama sunucusu (Jump Host):** bağlantı bir ya da birkaç SSH sunucusunun üzerinden geçer; SSH, SFTP, SCP, Telnet, ham TCP, RDP ve VNC ile çalışır
- **SSH tünelleri:** yerel, uzak ve SOCKS port yönlendirme; oturumla birlikte açılır
- **SSH Agent:** Windows OpenSSH agent ve Pageant içindeki anahtarlarla giriş
- **Yeniden bağlanma:** kopan SSH, Telnet ve ham TCP bağlantısı kendiliğinden geri kurulur; `exit` ile ya da sunucunun kapattığı oturuma karışmaz, `reload` sonrası cihazı bekler
- **Son sekmeler:** program kaldığınız sekmelerle açılır, siz istemeden bağlanmaz (ayarlardan değiştirilir)
- **Çıktı renklendirme:** `up`, `down`, `error` gibi durumlar ve IP / MAC adresleri renklenir
- **Komutlar ve makrolar:** sık kullanılan komutları saklar, yazdıklarınızı makro olarak kaydeder; tek tıkla etkin terminale ya da MultiExec terminallerine gönderir; `interface {port}` gibi alanları gönderirken sorar. Cisco, Aruba CX, Huawei, Comware, FortiGate ve Linux için hazır komut paketleri vardır
- **Terminal ayarları:** yazı tipi, geçmiş satır sayısı, pencere saydamlığı; düzenli ifadeyle (regex) arama
- **Sık kullanılanlar:** seçtiğiniz oturumlar ağacın en üstünde durur
- **Etiketler:** oturumları etiketle arama
- **RDP görüntüsü:** pencereye uydurma, sabit çözünürlük, %100-250 ölçek, tam ekran (çıkış: Ctrl+Alt+Break)
- **Seri konsol:** port numarası her bağlanışta Windows'tan otomatik bulunur (hızlı bağlan: `com` ya da `com:115200`)
- **Klasör ağacı:** sürükle-bırak, arama, çoğaltma, notlar
- **Bölünmüş ekran:** tek, yan yana iki ya da dörtlü görünüm
- **MultiExec:** yazılanı işaretli tüm terminallere birden gönderir
- **Durum renkleri:** yeşil hazır, sarı uyarı (yavaş, bağlanıyor ya da hizmet kapalı), kırmızı bağlantı yok
- **SFTP:** dosya indirme ve yükleme (çift tıklama indirir)
- **Metin editörü:** bilgisayardaki dosyaları açar, kaydeder; seçili metni ya da tüm dosyayı satır satır terminale gönderir
- **Şifreli oturum kayıtları:** uygulama içinde izlenir, istenirse saat damgalı düz metne aktarılır
- **Çıktıyı dosyaya alma:** terminaldeki tüm metni kaydeder (Ctrl+Shift+S) ya da PuTTY gibi gelen çıktıyı canlı olarak `.log` dosyasına yazar; oturum ayarından her bağlantıda kendiliğinden başlatılabilir. Bu dosyalar şifresizdir
- **Yedekleme:** şifreli yedek alma ve geri dönme, günlük otomatik yedek (son 10)
- **Parola hatırlama:** oturumda parola yoksa sorulur; "kaydet" işaretliyse sunucu kabul edince kasaya yazılır (SSH, SFTP, SCP, RDP, VNC); Telnet'te kayıtlı giriş kendiliğinden yazılır
- **İçe aktarma:** MobaXterm (`.mxtsessions`, `MobaXterm.ini`) ve mRemoteNG (`confCons.xml`, parolalar dahil)
- **Dil:** Türkçe ve İngilizce; ilk açılışta Windows diline göre seçilir, tema menüsünden değiştirilir
- **Temalar:** Grafit, Siyah, Açık, Açık + siyah terminal, Lacivert
- **Taramadan bağlanma:** bulunan cihazda hizmete tıklayın (SSH, RDP, Telnet, web) ya da sağ tuş menüsünü kullanın
- **Güncelleme denetimi:** istendiğinde ya da (açılırsa) günde bir kez GitHub'daki son sürüme bakar; kendisi indirmez, kurmaz
- **Ağ araçları:** açık portlar, ağ tarayıcı, port tarayıcı, TFTP ve FTP sunucusu

## Kısayollar

| İşlem | Kısayol |
|---|---|
| Kopyala / yapıştır | Fareyle seç / sağ tuş (ya da Ctrl+Shift+C / V) |
| İlk dokuz komutu gönder | Ctrl+Shift+1…9 |
| Terminalde ara | Ctrl+Shift+F |
| Terminal metnini kaydet | Ctrl+Shift+S |
| Yazı boyutu | Ctrl + fare tekerleği |
| Bağlantıyı aç | Ctrl + tıklama |
| Break sinyali (seri, Telnet) | Ctrl+Shift+B |
| Şimdi kilitle | Ctrl+Shift+L |
| Yeni oturum | Ctrl+N |
| Sekme değiştir / kapat | Ctrl+Tab / Ctrl+F4 (odak terminalde değilken) |

## Gereksinimler

Windows 10 1809+ / 11 (x64) ve Edge WebView2 Runtime (Windows 11'de hazır gelir). .NET Framework 4.8 Windows ile gelir.

## Veriler ve güvenlik

- Kurulum yok: zip'i açın, `NetcubeTerm.exe` dosyasını çalıştırın. Her şey tek exe'nin içindedir.
- Veriler `%APPDATA%\NetcubeTerm` klasöründedir. Taşınabilir kullanım için exe'nin yanına `data` adlı bir klasör açın.
- `vault.ncv`: AES-256-GCM. Anahtar, Argon2id (64 MB, 3 tur) ile ana paroladan türetilen anahtarla sarılır. **Ana parola unutulursa veriler kurtarılamaz.**
- `logs\*.nclog`: her kaydın anahtarı ayrıdır; değiştirme ve kesilme fark edilir. Sunucudan gelen çıktı kaydedilir; ekranda görünmeyen parolalar kayda girmez.
- `configs\*.nclog`: cihaz yapılandırmaları, kayıtlarla aynı biçimde şifreli.
- `plans\*.nclog`: hazırlanan planlar ve denetimler, aynı biçimde şifreli. Planlama sayfasının ağ erişimi yoktur. Sayfadan dışa aktarılan dosyalar şifresizdir.
- `backups\`: günlük otomatik yedekler. Aynı diskte durur; disk arızasına karşı "Yedek al" ile başka yere de kopyalayın.
- SSH sunucu anahtarları ilk bağlantıda onaylatılır, değişirse uyarı verilir.
- Kasa açıkken veriler bellekte çözülmüş durur. Otomatik kilit yalnızca ekranı korur; bağlantılar sürdüğü için veriler bellekte kalır.
- Yapılandırma yedeği yalnızca okuma komutları gönderir. Aynı giriş üç kez reddedilirse hesap kilitlenmesin diye durur.
- Siz açmadıkça (günlük yedek, "aç ve bağlan" ayarı, erişim denetimi) program açılışta hiçbir yere bağlanmaz; güncelleme denetimi varsayılan olarak kapalıdır ve GitHub'a kişisel bilgi göndermez.
- Tüneller bu bilgisayarda yalnızca 127.0.0.1 üzerinde dinler.
- TFTP, FTP, Telnet, ham TCP ve VNC şifresizdir; yalnızca güvenilen ağda ya da atlama sunucusu üzerinden kullanın.

## İmza politikası (Code signing policy)

**Durum:** sürümler henüz dijital imzalı değil. SignPath Foundation'ın açık kaynak projelere verdiği ücretsiz imza için başvuru hazırlanıyor. Onaylanırsa şu geçerli olacak:

> Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org)

- **Kodu yazan ve inceleyen (committer, reviewer):** [eesen77](https://github.com/eesen77). Dışarıdan gelen her değişiklik birleştirilmeden önce incelenir
- **İmzayı onaylayan (approver):** [eesen77](https://github.com/eesen77). Her sürüm ayrı ayrı, elle onaylanır
- **Derleme:** yalnızca bu depodaki koddan, [GitHub Actions](https://github.com/eesen77/netcube-terminal/actions) üzerinde derlenen dosyalar imzalanır

**Gizlilik:** program, siz istemedikçe başka sistemlere bilgi göndermez. Yalnızca sizin açtığınız ya da zamanladığınız bağlantıları kurar. Güncelleme denetimi varsayılan olarak kapalıdır; açarsanız ya da elle başlatırsanız GitHub'a son sürüm sorulur ([GitHub gizlilik bildirimi](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)). Terminal, Windows'un Microsoft Edge WebView2 bileşeniyle gösterilir; bu bileşen Windows ayarlarınıza göre Microsoft'a tanılama verisi gönderebilir ([Microsoft gizlilik bildirimi](https://privacy.microsoft.com/privacystatement)).

**Kaldırma:** `NetcubeTerm.exe` dosyasını ve geçici dosyaların durduğu `%LOCALAPPDATA%\NetcubeTerm` klasörünü silin. Kayıtlı oturumları da silmek isterseniz `%APPDATA%\NetcubeTerm` klasörünü kaldırın; bu geri alınamaz.

## Geliştirme

```powershell
dotnet test          # derler ve testleri çalıştırır
.\publish.ps1        # dist\ altında tek exe içeren zip üretir
```

Arayüz metinleri kaynakta Türkçedir (`Tr("…")`, `TrF($"…")`, XAML'de `{v:Tr '…'}`); İngilizceleri `Assets\en.txt` dosyasındadır. Çevirisi eksik metin testlerde yakalanır.

Ürün adı `App.xaml.cs` içindeki `Brand` sınıfında, temalar `Views\Theme.cs` ve `terminal.js`, simge `Assets\app.ico` dosyasındadır.

## Lisans

[MIT](LICENSE) © 2026 NetCube. Kullanılan bileşenlerin lisansları: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
