# SesOku

Windows görev çubuğunda çalışan, metinleri ve belgeleri sesli okuyan küçük bir uygulama (C# WPF, .NET 10).
A small Windows tray app that reads text and documents aloud.

## Özellik / Feature
**Ekranın üstündeki ince oynatıcı çubuğuyla PDF, Word ve TXT dosyalarını (veya yerel komutla gönderilen metni) Türkçe/İngilizce sesli okur.**
Reads PDF, Word and TXT files aloud from a thin always-on-top player bar, in Turkish or English.

- Dosyayı çubuğa sürükle ya da panelden seç / drag a file onto the bar or pick it in the panel
- Önceki / duraklat / sonraki / durdur, hız 0.75x–2x
- Sesler: Windows (çevrimdışı), Piper (çevrimdışı, isteğe bağlı), Azure Speech (kendi anahtarınla)
- Boştayken CPU ≈ 0 (olay tabanlı, yoklama yok)

## Kurulum / Install
1. [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) kur.
2. [Releases](../../releases) sayfasından `SesOku.zip` indir, aç, `SesOku.exe` çalıştır.
3. Tepsi simgesine tıkla → panel açılır.

## Derleme / Build
```
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

## Metin gönderme / Send text
Uygulama `127.0.0.1:47615` üzerinde dinler: `POST /oku` ile `{"title":"...","text":"..."}`.
Metin otomatik okunmaz; "Dinlet" ile başlatılır.

## İsteğe bağlı sesler
- **Piper:** [Piper](https://github.com/rhasspy/piper) (`piper_windows_amd64.zip`) ve ses modelini `piper\piper\` klasörüne, exe'nin yanına koy (`tr_TR-dfki-medium.onnx`, `en_US-amy-medium.onnx` + `.json`).
- **Azure:** Azure Speech anahtarını kopyala, tepsi menüsünde "Azure anahtarını panodan al".
- Edge sesleri resmi olmayan bir yol; Microsoft doğrulamayı değiştirdiği için şu an çalışmayabilir.

## Katkı / Contributing
Kaynak açık, ama değişiklikler yalnızca depo sahibi tarafından yapılır. Fork'layıp kendi sürümünü yapabilirsin (MIT).

## Lisans
MIT © Mehmet Kıran
