# HarmonyShell

Windows için **HarmonyOS 5 PC** tasarım dilinde alt görev çubuğu (navbar) ve masaüstü kabuğu.

## Klasör Yapısı

- `ui/` — React + TypeScript + Tailwind CSS + Framer Motion ile hazırlanan HarmonyOS PC alt navbar arayüzü.
- `shell/HarmonyShell/` — C# (.NET 10) + WPF + WebView2 yerli Windows kabuğu:
  - `SHAppBarMessage` ile ekranın altından 50px AppBar alanı ayırır.
  - `Shell_TrayWnd` (ve ikincil monitör görev çubuklarını) güvenli biçimde gizler; çıkışta veya acil kısayolda otomatik geri getirir.
  - `SetWinEventHook` + `EnumWindows` ile gerçek açık Windows pencerelerini ve `.exe`/UWP ikonlarını anlık çeker.
  - Windows'ta sabitlenmiş görev çubuğu kısayollarını ilk açılışta otomatik içeri alır (`%APPDATA%\HarmonyShell\pinned.json`).
  - Canlı Windows Core Audio ses (fare tekerleği ile ses ayarı dahil), gerçek pil durumu, WlanAPI Wi-Fi / Ethernet, klavye dili (`TR`/`EN`) ve tam ekran oyun/video otomatik gizleme içerir.

## Çalıştırma

Tek komutla Windows üzerinde başlatmak için:

```powershell
.\start-harmony.ps1
```

### Güvenlik ve Kontroller

- **Acil kurtarma kısayolu:** `Ctrl + Alt + Shift + R` — Windows görev çubuğunu anında geri getirir ve HarmonyShell'i kapatır.
- **Ayarlar & Çıkış menüsü:** Sağ alttaki `^` simgesine veya en sağdaki renkli **Celia** halkasına tıklayarak **İkon Stili** (`HarmonyOS Squircle` / `Orijinal Windows`), **Cam Teması** (`Koyu Cam` / `Açık Cam`), **Windows Görev Çubuğunu Göster/Gizle** ve **Çıkış** seçeneklerine ulaşabilirsiniz.
- **Tarayıcı önizlemesi:** `cd ui; npm run dev` → `http://localhost:5173/`
