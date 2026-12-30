### Yenilikler
- **Değişiklik planlama ve denetim:** ayrı bir ürün olan NetCube Intent artık Netcube Term'in içinde (Araçlar menüsü ya da oturuma sağ tık).
  - **Yapılandırmayı denetle:** cihazın son yedeğini, cihaza bağlanmadan inceler; güvenlik puanı, bulgular ve düzeltme komutları verir.
  - **Değişiklik planla:** isteğinizi yazarsınız; komut, doğrulama, geri alma, fark ve risk değerlendirmesi hazırlar.
  - Planlar şifreli saklanır ve yedeklere girer. Eski Intent'ten dışa aktardığınız işler içe aktarılabilir.
  - Hiçbir komut cihaza kendiliğinden gönderilmez. Çıktılar taslaktır; model ve sürümünüze göre doğrulayın. Cisco IOS-XE, Aruba CX ve Huawei VRP desteklenir.

**Kurulum yok:** zip'i açın, `NetcubeTerm.exe` dosyasını çalıştırın. Güncelliyorsanız programı kapatıp eski exe'nin yerine yenisini koyun; oturumlarınız ve ayarlarınız korunur. Exe henüz dijital imzalı olmadığı için Windows SmartScreen uyarı gösterebilir. [İmza politikası (Code signing policy)](https://github.com/eesen77/netcube-terminal#readme)

---

**Change planning and audit:** NetCube Intent, formerly a separate product, is now part of Netcube Term (Tools menu, or right-click a session). It audits the newest stored configuration without connecting to the device, and drafts changes with commands, verification, rollback, diff and risk assessment. Plans are stored encrypted. Nothing is ever sent to a device by itself; the output is a draft, so verify it for your model and version. Supports Cisco IOS-XE, Aruba CX and Huawei VRP.

Nothing to install: extract the zip and run `NetcubeTerm.exe`. The exe is not code signed yet, so Windows SmartScreen may show a warning. [Code signing policy](https://github.com/eesen77/netcube-terminal/blob/main/README.en.md)
