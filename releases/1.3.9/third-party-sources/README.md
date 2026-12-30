# Сторонние исходные материалы

Эта папка содержит исходный код сторонних компонентов DNO.Scan, а не собственный код DNO.Scan. Каждый компонент сохраняет оригинальную лицензию. При распространении официальных EXE, ZIP или RPM получатели должны иметь доступ к соответствующим исходникам LGPL-компонентов с того же места скачивания.

## Графические библиотеки

| Архив | Ревизия и происхождение |
|---|---|
| SkiaSharp-4.159.0-ba5e49b-source.zip | [SkiaSharp ba5e49b756852a9038d9cec881b4f02f90a954f9](https://github.com/mono/SkiaSharp/tree/ba5e49b756852a9038d9cec881b4f02f90a954f9) |
| Skia-native-m159-b2cfee4-source.zip | [mono/skia b2cfee470d3dd16c94fdc84e68184795aead852e](https://github.com/mono/skia/tree/b2cfee470d3dd16c94fdc84e68184795aead852e), ссылка submodule из SkiaSharp 4.159.0 |
| Skia-native-HarfBuzzSharp-4bed689-source.zip | [mono/skia 4bed689c9c9eb77a120c6a9d54af6a572c85d1c2](https://github.com/mono/skia/tree/4bed689c9c9eb77a120c6a9d54af6a572c85d1c2), дерево сборки HarfBuzzSharp 7.3.0.3 |
| HarfBuzz-7.3.0-4584bcd-source.zip | [harfbuzz 4584bcdc326564829d3cee3572386c90e4fd1974](https://github.com/harfbuzz/harfbuzz/tree/4584bcdc326564829d3cee3572386c90e4fd1974) — точная ревизия из DEPS предыдущего дерева |

Ревизии подтверждены метаданными NuGet и ссылками submodule официального репозитория. Архивы GitHub codeload содержат соответствующие собственные деревья и их build scripts; зависимости submodule не входят в эти архивы автоматически. Используйте официальные скрипты и DEPS для получения точных закреплённых зависимостей.

Проверка графа сборки текущей Skia: в **b2cfee4** GIF использует Wuffs (Apache-2.0), а не прежний libgifcodec. Точный Wuffs: [e3f919ccfe3ef542cfc983a82146070258fb57f8](https://skia.googlesource.com/external/github.com/google/wuffs-mirror-release-c.git/+/e3f919ccfe3ef542cfc983a82146070258fb57f8). В старом общем уведомлении HarfBuzzSharp встречается libmicrohttpd, но отдельная Windows-сборка HarfBuzz использует harfbuzz-subset.cc и не содержит MHD в списке входов. Новый скрипт Skia отключает tools, DNG SDK и piex. Сами бинарники не пересобирались из исходников — использованы оригинальные NuGet.

## NAPS2 и OCR

Соответствующие исходники SDK/Worker NAPS2 1.6.1 (LGPL-2.1-or-later) основаны на [c6c762214293097c522fc1b7656f106fbb66a7f2](https://github.com/cyanfish/naps2/tree/c6c762214293097c522fc1b7656f106fbb66a7f2). OCR: [naps2-tesseract 638c2e40b54eb2b30b00898e12a514448462da63](https://github.com/cyanfish/naps2-tesseract/tree/638c2e40b54eb2b30b00898e12a514448462da63), Tesseract 5.5.4 и его нативные зависимости. Модели [tessdata_fast 4.1.0](https://github.com/tesseract-ocr/tessdata_fast/tree/4.1.0). Все применимые лицензии см. в каталоге лицензий релиза.

Контрольные суммы всех опубликованных файлов — [SHA256SUMS.txt](https://github.com/SONIC2790/dno-scan/releases/download/v1.3.9/SHA256SUMS.txt).

## Windows OCR: 30.12.2026
Архив DNO.Scan-1.3.9-OCR-source.zip включает рецепт и SHA-256 независимой Windows сборки, оригинальную схему Linux, статические исходники и уведомления.
