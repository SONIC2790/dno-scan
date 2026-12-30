# DNO.Scan 1.3.8 — технический лицензионный аудит и проверка сборок

## Результат

Собственная часть распространяется по Freeware + restricted Source Available (No Derivatives). Эта лицензия не распространяется на сторонние компоненты и не ограничивает права LGPL §6. В каждой сборке 176 текстов и описаний лицензий (объединённый набор Windows/Linux), включая оригинальные notices, точный runtime inventory и копию корневого LICENSE.txt. Это техническая проверка комплектации, не юридическое заключение.

## Подтверждено

- NAPS2 SDK/Worker 1.6.1, точный исходный ревижен c6c762214293097c522fc1b7656f106fbb66a7f2, полный ZIP с проектами SDK и Worker и лицензиями; CRC проверен. SDK DLL лежат отдельно, совместимая модификация/замена разрешена. Worker отдельно заменяем, оригинальный Windows x86 single-file с .NET 10.0.15; его фактический embedded deps.json раскрыт и проверен (147 элементов bundle, 25 package/project entries), readiness проверена без TWAIN-сканирования. Включены реальные notices runtime .NET 8.0.34 для Windows/Linux и .NET 10.0.15 x86, System.Drawing.Common 9.0.3 и Microsoft.Win32.SystemEvents 9.0.3 из точных NuGet, NAPS2.Images.Gdi LGPL.
- PDFium 160.0.8193: SHA256 оригинальных бинарных архивов chromium/8193 совпали с упакованными DLL/SO; извлечены оригинальный LICENSE и все licenses/ каждой платформы.
- OCR: бинарники совпали с NAPS2.Tesseract.Binaries 1.5.0. Tesseract 5.5.4 и статические библиотеки Leptonica 1.87.0, libjpeg-turbo 3.2.1, libpng 1.6.59, zlib 1.4, GIFLIB 6.1.3, TIFF 4.7.2, WebP 1.6.0, OpenJPEG 2.5.4 получили оригинальные тексты. Архив OCR source содержит точные five pinned Linux source revisions, соответствующие Windows релизы и оригинальные upstream build scripts. tessdata_fast 4.1.0: оригинальная Apache-2.0 лицензия и исходные модели (три bundled .traineddata).
- Managed notices из точных upstream commits/версионных архивов: Avalonia 11.3.0 LICENSE+NOTICE, Google.Protobuf, Grpc.Core.Api, DNS, NAPS2.NTwain/Mdns, PDFtoImage, SharpZipLib, SimpleBase 1.3.1 commit fa6e85e7..., SixLabors.Fonts, StandardSocketsHttpHandler, Tmds.DBus, ZXing.Net, .NET packages. MicroCom 0.11.0 commit 7e773759... имеет идентичный оригинальный MIT LICENSE (SHA256 6ee769c9ac4dac9abb16b98b1341e9528ff9f4ab685481410d3376d14148f3a9).
- Skia/HarfBuzz: оригинальные NuGet native notices; точные wrapper/native/HarfBuzz исходные архивы собраны в release third-party-sources. Для Skia b2cfee4 в DEPS/BUILD.gn не обнаружены libgifcodec/microhttpd: активный GIF decoder Wuffs (Apache-2.0) подтверждён; его исходный ревижен/лицензия/атрибуция включены. В Windows старого wrapper vcxproj compile HarfBuzz отдельно, MHD упомянут лишь в общем старом notice. Точные active Skia dependency license/notice тексты дополнены.
- SANE — внешняя системная зависимость ROSA, не встроенная в RPM.

## Проверки

- Windows: standalone portable ZIP распакован, bundled OCR распознал русские и английские строки, Worker вернул ready; 32-bit Worker не использовал подключённый сканер. Полный synthetic NetworkScanner/Workspace test suite PASS: loopback, preview/cancel, orientation, PDF/TIFF/JPG/PNG, OCR, TXT/DOCX, QR/barcode, TLS, recovery, filters. Реальные синтетические Settings и About screenshot 1.3.8 сделаны в Avalonia без выполнения discovery/использования пользовательского журнала.
- ROSA: запуск из извлечённого RPM, ldd без missing libs, GUI открылась и завершилась штатно; OCR rus+eng прошёл (upstream Linux build не содержит TIFF, warning не помешал OCR). Последняя переупаковка меняет только 5 текстовых лицензионных файлов и описание, приложение, native библиотеки и OCR не изменены.
- Windows Setup собран Inno Setup; компилятор успешно включил весь staged payload, но не устанавливался поверх пользовательской системы. ZIP CRC, RPM cpio hashes, версии и права проверены. Из предыдущей фактически проверенной ZIP все non-license payload файлы побайтно совпали.

## Остаточные оговорки

- Физический WIA/TWAIN/SANE сканер не подключался; Worker был проверен только на запуск и сигнал ready. Полная побайтовая пересборка оригинальных NAPS2 Worker (требуется .NET SDK 10), native Skia/PDFium/Windows OCR не делалась. Точные источники/скрипты предоставляются; Microsoft Windows OCR upstream vcpkg script не закрепляет baseline, поэтому точный набор vcpkg patches/непрямых статических библиотек и toolchain flags до конца не воспроизведён.
- Патентные права, законность использования всех собственных логотипов и лицензия конкретного использования инструмента Inno Setup (non-commercial compiler notice) не устанавливаются автоматически открытыми лицензиями компонентов. Перед публичной раздачей обеспечить доступ к соответствующим LGPL источникам на тех же условиях, что к бинарникам; при коммерческой деятельности перепроверить условия средств сборки. Не описывать весь продукт как MIT, GPL или LGPL.

## Контрольные суммы

- 08abb06b53d0c3a3a8a3e7eff339beb0535ba2d3982ff11009ae4432c1245ab9  NAPS2-SDK-1.6.1-corresponding-source-c6c7622.zip

Историческая проверка. Устаревший выпуск снят с публичного распространения; актуален 1.3.9.
