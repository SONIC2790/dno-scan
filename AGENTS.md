# DNO.Scan — заметки для разработки

## Сборка и запуск
- Нужен .NET SDK 8. `global.json` закрепляет версию 8.0.428 (`rollForward: latestFeature`).
- Сборка из корня: `dotnet build` (решение `DNO.Scan.sln`, проект `src/DNO.Scan.App`).
- Запуск: `dotnet run --project src/DNO.Scan.App`.
- Exe для Windows: `dotnet publish src/DNO.Scan.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false`. Результат в `src/DNO.Scan.App/bin/Release/net8.0/win-x64/publish/`, рядом должен лежать `NAPS2.Worker.exe` (его копирует цель `CopyNaps2Worker`). Переименование в `DNO.Scan.exe` делается вручную (копией), `AssemblyName` не трогать: ломает `avares://` ресурсы Avalonia.
- Не передавайте `-p:AssemblyName=...` в командной строке: свойство уходит и в `DNO.Scan.Core`, и сборка падает с «Ambiguous project name».
- Падение exe в single-file: причина пишется в `%AppData%\DNO.Scan\crash.log`.
- Если приложение запущено, сборка падает с MSB3021/MSB3027 на копировании `DNO.Scan.App.exe`. Закройте окно и соберите снова.

## Структура
- `src/DNO.Scan.App` — Avalonia 11, тема в `Theme.axaml`, цвета акцента переопределены в `App.axaml`.
- `WindowChrome.cs` — общая полоса заголовка для окон (цвет по активности, перетаскивание).
- `src/DNO.Scan.Core` — профили (`ScanProfile`, JSON в `ProfileStore`) и `ScanService` поверх NAPS2.Sdk 1.6.1. NAPS2 подключён только в этом проекте.
- `MainWindow` и `SettingsWindow` работают через `ScanService`. Предпросмотр — первая страница при 100 dpi, «Сканировать» — полный проход по профилю.
- Пакеты NAPS2 `NAPS2.Images.Skia` и `NAPS2.Sdk.Worker.Win32` (TWAIN) версии 1.6.1. Для Linux нужен `SkiaSharp.NativeAssets.Linux`, пока не добавлен.
- Сканирование на реальном устройстве не проверено: в среде разработки нет сканера.
