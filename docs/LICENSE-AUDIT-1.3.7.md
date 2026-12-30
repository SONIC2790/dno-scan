# DNO.Scan 1.3.7 — проверка лицензий (26.12.2026)

## Вывод

Собственная часть DNO.Scan может оставаться Freeware + restricted Source Available (No Derivatives) при выполнении условий сторонних лицензий. Безусловной обязанности открыть собственный код по проверенному составу не обнаружено. Однако готовые пакеты не следует считать полностью проверенными на соответствие лицензиям: ниже перечислены конкретные пробелы. Это техническая проверка, не юридическое заключение. Ничего в бинарниках не менялось.

## Проверенные файлы

* DNO.Scan-1.3.7-Windows-x64.zip — SHA256 a2c48fbd278a2ac9cdc9fda2727bcb26492d76eca75d86888238f011dba77ab8; 348 записей.
* DNO.Scan-Setup-1.3.7.exe — SHA256 9274929b2e15de69c3fd53d9396a477cb35b3adbe4afbf01c689c06630596276; проверены конфигурация сборки, хеш и Windows staging, не распаковывался сам Setup.
* dno-scan-1.3.7-2.x86_64.rpm — SHA256 9975db114cda3aa56906aa477b4537c7e4d0fe5209160a084786441989cd3204; 350 записей в RPM, 53 файла лицензий, только Linux-вариант OCR, NAPS2.Worker.exe не упакован.
* Проверены манифесты deps.json обеих публикаций, NuGet nuspec и локальные тексты лицензий, реальный Windows TWAIN worker и исходный архив NAPS2, Windows OCR --version. Проверены идентичность Windows/Linux PDFium официальным архивам и моделей tessdata_fast 4.1.0.
 
## Состав и условия

| Компонент | Лицензия / условия |
|---|---|
| DNO.Scan | Собственные условия, ограниченные правами сторонних компонентов |
| NAPS2.Sdk, Escl, Images, Images.Skia, Internals, SDK.Worker.Win32 1.6.1 | LGPL-2.1-or-later как альтернативная лицензия; не GPL целого NAPS2. Исходники/заменяемость, право отладки модификаций. Windows Worker содержит также Images.Gdi; отдельно заменяется/пересобирается весь worker. |
| Avalonia 11.3.0 (все runtime-модули) | MIT |
| Avalonia.Angle.Windows.Natives 2.1.22045.20230930 | BSD-3-Clause, upstream third-party licenses |
| SkiaSharp 4.159.0 / native Win32 и Linux.NoDependencies | MIT оболочка, смешанные лицензии нативной Skia и сторонних частей; см. notices и уточнения ниже |
| HarfBuzzSharp 7.3.0.3 / нативные Win32 и Linux | MIT/Old MIT и сторонние уведомления |
| PDFtoImage 6.0.0 | MIT |
| bblanchon.PDFium 160.0.8193 Win32/Linux | NuGet Apache-2.0, упаковщик MIT, PDFium BSD-3-Clause и его транзитивные лицензии |
| NAPS2.Tesseract.Binaries 1.5.0 / Tesseract 5.5.4 | Apache-2.0; сторонние статически встроенные библиотеки |
| tessdata_fast 4.1.0 eng/rus/osd | Apache-2.0; точные файлы сверены |
| BitMiracle.LibTiff.NET 2.4.660 | BSD-подобная, включает уведомления IJG, LibTIFF, ComponentAce |
| NAPS2.PdfSharp 1.0.2 | MIT |
| NAPS2.Mdns 1.0.1, NAPS2.NTwain 1.0.1, NAPS2.Wia 2.0.3 | MIT |
| Google.Protobuf 3.29.3 | BSD-3-Clause |
| Grpc.Core.Api 2.67.0 | Apache-2.0 |
| GrpcDotNetNamedPipes 3.1.0 | лицензия из пакета |
| Makaretu.Dns 2.0.1 | MIT, подтверждено по точному commit 701463d2091e6d98d4cc4490abb0e0ead8ae2985 |
| MicroCom.Runtime 0.11.0, SharpZipLib 1.4.2, StandardSocketsHttpHandler 2.2.0.10, Tmds.DBus.Protocol 0.21.2 | MIT |
| SimpleBase 1.3.1 | NuGet указывает Apache URL; нужен точный оригинальный текст версии |
| SixLabors.Fonts 1.0.1 | Apache-2.0; не путать с более новыми версиями |
| ZXing.Net 0.16.11 | Apache-2.0 |
| Microsoft.Bcl.AsyncInterfaces, Extensions.DependencyInjection.Abstractions, Extensions.Logging.Abstractions, Collections.Immutable, Diagnostics.DiagnosticSource, Formats.Nrbf, Reflection.Metadata, Resources.Extensions, Threading.Tasks.Dataflow 10.0.10; IO.Pipelines 8.0.0 | MIT, сопутствующие notices |
| .NET runtime 8.0.34 (основное приложение), 10.0.15 x86 (внутри NAPS2.Worker) | MIT + сторонние уведомления; нужно добавить оригинальные runtime notices обеих версий |
| SANE (ROSA) | отдельная системная зависимость sane-backends, системные лицензии, SANE API допускает проприетарный frontend; не включена в RPM |
| Inno Setup | собственная разрешительная лицензия инструмента; сохранить авторские уведомления и учитывать условия конкретной версии/характера использования |

## Обнаруженные пробелы и действия перед публичным выпуском

1. Установщики не содержат полные оригинальные тексты для каждого runtime-пакета, а имеющийся THIRD-PARTY-NOTICES-RU ссылается на 1.3.6. Добавить оригинальные MIT/Apache/BSD notices, авторов и точные версии (в частности Avalonia, protobuf, gRPC, SimpleBase, SharpZipLib, DNS, SixLabors, ZXing, .NET runtime pack 8.0.34 и .NET 10.0.15 worker).
2. PDFium: SHA256 win DLL c77f05e64e9f096bf2f1259cb0223510463c895232e4aa4eca210a4f5c972341, Linux SO 1142a56ba73b59095b561a3e77748a7be9bf07fdf4b33cc1038b58e2f0c30120 совпадают с релизом chromium/8193. Существующий LICENSE-PDFium.txt содержит BSD и Apache, но не полный комплект. В официальных архивах есть отдельные LICENSE и 17 файлов licenses/ (libpng, Abseil, lcms, FreeType, fast_float, agg23, LLVM-libc, zlib, ICU, simdutf, PDFium, HarfBuzz, libjpeg-turbo, Dragonbox, Highway, OpenJPEG). Приложить оригинальный полный каталог из соответствующего архива вместе с LICENSE; сохранить все обязательные признания авторства.
3. OCR: NuGet устанавливает идентичные upstream бинарники Tesseract (Windows 471c053603e27e9926cacc5176f2a02b741cca01f76081365203df9fc9eccc4c; Linux da5b7d8650ff2fc259601bb8df499a2f500393de8a1f7a552d00f54db9beac81). Windows --version: Tesseract 5.5.4, Leptonica 1.87.0, libgif 6.1.3, libjpeg-turbo 3.2.1, libpng 1.6.59, libtiff 4.7.2, zlib 1.4, libwebp 1.6.0, libopenjp2 2.5.4. Upstream Windows script использует vcpkg static без зафиксированного baseline, Linux script статически собирает Leptonica, libjpeg-turbo, libpng, zlib. Собрать оригинальные соответствующие notices (не ограничиваться Apache Tesseract); проверить дополнительные транзитивные библиотеки TIFF и Windows runtime. В Linux подмодули привязаны к исходному ревижену 638c2e40b54eb2b30b00898e12a514448462da63. Модели совпадают с официальным tessdata_fast 4.1.0: eng 7d4322bd2a7749724879683fc3912cb542f19906c83bcc1a52132556427170b2; rus e16e5e036cce1d9ec2b00063cf8b54472625b9e14d893a169e2b0dedeb4df225; osd 9cf5d576fcc47564f11265841e5ca839001e7e6f38ff7f7aacf46d15a96b00ff.
4. NAPS2: точный архив исходников c6c762214293097c522fc1b7656f106fbb66a7f2 уже существует рядом с пакетами, но его нужно сделать публично доступным рядом с каждым скачиваемым бинарником. Основной процесс .NET onedir, DLL заменяемы; отдельно Windows worker побайтно совпадает с NuGet, содержит 147 элементов (single-file trimmed, self-contained .NET 10.0.15 x86 и SDK, Images.Gdi). Необходима инструкция сборки/замены worker из соответствующего исходного кода, проверить воспроизводимость и отсутствие блокировок модифицированных совместимых версий. Явно исключить из запретов собственной лицензии права на модификацию для собственного использования и reverse engineering для отладки модификаций LGPL в объеме §6. Не распространять собственный код NAPS2 по ограничительным условиям.
5. Нативные Skia/HarfBuzz: notices изготовителя уже есть, но содержат альтернативные лицензии (GIF MPL 1.1/GPL 2/LGPL 2.1; FreeType FTL/GPL; старый общий notice упоминает libmicrohttpd). Новая Skia 4.159 notice не упоминает MHD; в реальных Skia/HarfBuzz бинарниках проверенные строки MHD не найдены, что не доказывает отсутствия статически скомпилированного кода. Сверить точные native build manifests/коммиты, при наличии GIF MPL или LGPL выполнить условия соответствующего исходного кода/пересборки; выбрать разрешительные альтернативы, где доступны. ANGLE: сохранить оригинальные зависимости из проверенного native build. Не считать общий notice доказательством фактического включения GPL.
6. В README и на странице скачивания указать лицензию собственной части, отдельно источники/лицензии сторонних компонентов и контрольные суммы. Для ROSA сохранить SANE как системную зависимость. Проверить права на собственные логотипы/изображения и наличие патентов в конкретной юрисдикции; наличие OSS-лицензии не гарантирует любых патентных прав. Не заявлять абсолютную юридическую гарантию.

## Первичные источники

- https://github.com/cyanfish/naps2/discussions/880 — пояснение автора о двойном лицензировании SDK.
- https://github.com/cyanfish/naps2/tree/c6c762214293097c522fc1b7656f106fbb66a7f2 — соответствующий SDK/Worker.
- https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html — условия LGPL 2.1.
- https://github.com/bblanchon/pdfium-binaries/releases/tag/chromium%2F8193 — оригинальные бинарники и уведомления PDFium.
- https://github.com/cyanfish/naps2-tesseract/tree/638c2e40b54eb2b30b00898e12a514448462da63 — точные исходные скрипты OCR.
- https://github.com/tesseract-ocr/tessdata_fast/tree/4.1.0 — модели.
- https://www.sane-project.org/license.html — системная SANE.
- https://bitmiracle.github.io/libtiff.net/help/articles/license.html — LibTiff.NET.
- https://jrsoftware.org/isinfo.php — Inno Setup.
