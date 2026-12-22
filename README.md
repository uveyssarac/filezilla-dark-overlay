# filezilla-dark-overlay

An unofficial dark theme for the FileZilla client on Windows.

[Türkçe](#türkçe)

![FileZilla with the dark overlay, showing demo files](screenshot.png)

FileZilla 3.72.1 has no dark mode on Windows. This small program places a
click-through layer over FileZilla's windows and inverts their colors with the
Windows Magnification API. It does not modify FileZilla's files or settings,
inject code into it, or use the network.

## Build and run

Requires 64-bit Windows and .NET Framework 4, which Windows 10 and 11 include.

1. Download or clone this repository.
2. Run `build.cmd`. It uses the C# compiler that ships with Windows.
3. Start `FileZillaDark.exe`. It launches FileZilla if it is not already running,
   and exits when FileZilla exits.

Press **Ctrl+Shift+F12** to turn the dark theme on or off.

## Limitations

- Tested only on Windows 11 with FileZilla 3.72.1 at 100% scaling.
- Drop-down menus should be darkened too, but this has not been tested.
- The overlay may trail slightly while you drag a window.
- File and folder icons change color. This keeps ClearType text sharp.
- FileZilla must be installed in the default `Program Files` folder to be launched
  automatically. Otherwise, start FileZilla first.

To adjust the colors, edit the constants at the top of `FileZillaDark.cs` and rebuild.

## Türkçe

Windows'taki FileZilla için resmî olmayan karanlık tema. FileZilla'nın dosyalarına
ve ayarlarına dokunmaz; pencerelerinin üstüne renkleri çeviren, tıklamaları geçiren
bir katman koyar.

1. Depoyu indir ve `build.cmd` dosyasını çalıştır.
2. `FileZillaDark.exe` ile başlat. FileZilla kapalıysa onu da açar.
3. **Ctrl+Shift+F12** ile temayı aç veya kapat.

## License

[MIT](LICENSE). Not affiliated with or endorsed by the FileZilla project.
