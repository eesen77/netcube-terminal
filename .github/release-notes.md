### Yenilikler
- **Uygulama kılavuzu:** hazırlanan plan artık açıklamalı bir belge olarak da çıkar: hazırlık listesi, doldurulacak değerler, her adımın ne yaptığı ve komutları, doğrulama, kaydetme ve geri dönüş. Tek HTML dosyası olarak indirilir, yazdırılabilir; Türkçe ya da İngilizce.
- **Eski switch modelleri:** Cisco Catalyst 2960-X / 2960-XR ve Catalyst 1000 (klasik IOS) ile Aruba ProCurve / ArubaOS-Switch (2530, 2540, 2620, 2910al, 2920, 2930F, 2930M, 3810M, 5400R) planlama ve denetimde desteklenir. ProCurve yedekleri de denetlenebilir.
- **Yalnızca okur:** planlama cihaza hiçbir komut göndermez. Lab paketindeki komut gönderen örnek betikler (Ansible, Netmiko) kaldırıldı, yerine kılavuz geldi.
- **Kullanım kılavuzu:** programın ekran görüntülü anlatımı [PDF olarak](https://github.com/eesen77/netcube-terminal/blob/main/docs/NetcubeTerm-Kullanim-Kilavuzu.pdf) hazır.
- **Düzeltme:** izin verilen yönetim ağı /24, /16 ve /30 dışında yazıldığında üretilen maske yanlış oluyordu.

Komutlar üretici belgelerine göre hazırlanır ama her model ve sürümde denenmemiştir; uygulamadan önce kendi cihazınız için doğrulayın.

**Kurulum yok:** zip'i açın, `NetcubeTerm.exe` dosyasını çalıştırın. Güncelliyorsanız programı kapatıp eski exe'nin yerine yenisini koyun; oturumlarınız ve ayarlarınız korunur. Exe henüz dijital imzalı olmadığı için Windows SmartScreen uyarı gösterebilir. [İmza politikası (Code signing policy)](https://github.com/eesen77/netcube-terminal#readme)

---

**Implementation guide:** a plan can now be downloaded as one explained, printable HTML document: preparation list, values to fill in, what each step does and its commands, verification, saving and rollback, in English or Turkish. **Older switches:** Cisco Catalyst 2960-X / 2960-XR and Catalyst 1000 (classic IOS), and Aruba ProCurve / ArubaOS-Switch (2530 to 5400R) are supported in planning and auditing. **Read-only:** the planner never sends commands; the example push scripts (Ansible, Netmiko) were removed from the lab bundle. **Fixed:** the mask was wrong when the permitted management network was not a /24, /16 or /30. The commands follow the vendor documentation but have not been tried on every model and version, so verify them for your device.

Nothing to install: extract the zip and run `NetcubeTerm.exe`. The exe is not code signed yet, so Windows SmartScreen may show a warning. [Code signing policy](https://github.com/eesen77/netcube-terminal/blob/main/README.en.md)
