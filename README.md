# Sertach UI

Windows için yerel alt görev çubuğu (navbar) ve masaüstü kabuğu.

## Klasör Yapısı

- `ui/` — React + TypeScript + Tailwind CSS + Framer Motion ile hazırlanan Sertach UI arayüzü.
- `shell/SertachUI/` — C# (.NET 10) + WPF + WebView2 yerli Windows kabuğu:
  - `SHAppBarMessage` ile ekranın altından 50px AppBar alanı ayırır.
  - `Shell_TrayWnd` (ve ikincil monitör görev çubuklarını) güvenli biçimde gizler; çıkışta veya acil kısayolda otomatik geri getirir.
  - `SetWinEventHook` + `EnumWindows` ile gerçek açık Windows pencerelerini ve `.exe`/UWP ikonlarını anlık çeker.
  - Windows'ta sabitlenmiş görev çubuğu kısayollarını ilk açılışta otomatik içeri alır (`%APPDATA%\sertachUI\pinned.json`).
  - Canlı Windows Core Audio ses (fare tekerleği ile ses ayarı dahil), gerçek pil durumu, WlanAPI Wi-Fi / Ethernet, klavye dili (`TR`/`EN`) ve tam ekran oyun/video otomatik gizleme içerir.

## Çalıştırma

Geliştirme sırasında VS Code'da **Run Sertach UI Development (PowerShell)** görevini çalıştırın veya kök klasörde `powershell -NoProfile -ExecutionPolicy Bypass -File .\start-sertachui-dev.ps1` komutunu kullanın. Betik Vite geliştirme sunucusunu başlatır ve WPF kabuğunu `--dev` ile açar; arayüz değişiklikleri geliştirme sunucusundan yüklenir, `publish\SertachUI.exe` kilitlenmez. Uygulamadan çıkınca betik geliştirme sunucusunu da kapatır. Uygulamayı başlatmadan önce çalışan bir Sertach UI örneğini kapatın.

Tek dosyalı, .NET çalışma zamanını içinde taşıyan Windows EXE üretmek veya çalıştırmak için **Build Sertach UI EXE** ya da **Run Sertach UI EXE** görevini kullanın. EXE `publish\SertachUI.exe` konumuna çıkar; UI ve dil dosyaları içine gömülür ve ilk açılışta `%LOCALAPPDATA%\sertachUI\App` altına çıkarılır. WebView2 Runtime Windows'ta kurulu olmalıdır. EXE yayını için arayüz önce derlenir; uygulama çalışırken aynı EXE dosyası yeniden yayımlanamaz.

Sertach UI çalışırken üst çubuktaki **Sistem Tepsisi** panelinde kendi logosunu gösterir; logoya tıklamak ayarları açar, sağ tıklamak ayarlar ve güvenli çıkış seçeneklerini sunar. Windows'un yerel bildirim alanındaki kurtarma simgesi de görev çubuğu geri yüklendiğinde kullanılabilir.

### Güvenlik ve Kontroller

- **Acil kurtarma kısayolu:** `Ctrl + Alt + Shift + R` — Windows görev çubuğunu anında geri getirir ve Sertach UI'yi kapatır.
- **Ayarlar & Çıkış menüsü:** Sağ alttaki `^` simgesine veya en sağdaki Sertach UI logosuna tıklayarak **İkon Stili** (`Sertach UI Squircle` / `Orijinal Windows`), **Cam Teması** (`Koyu Cam` / `Açık Cam`), **Windows Görev Çubuğunu Göster/Gizle** ve **Çıkış** seçeneklerine ulaşabilirsiniz.
- **Tarayıcı önizlemesi:** `cd ui; npm run dev` → `http://localhost:5173/`
