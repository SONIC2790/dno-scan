# DNO.Scan 1.3.5 — исправление ROSA/MOS (25.12.2026)

## Причина
Ошибка при инициализации Avalonia/SkiaSharp: загруженный libSkiaSharp ABI 88.1 несовместим с managed SkiaSharp 4.159.0 (поддерживает ABI [159.0, 160.0)). Avalonia 11.3.0 транзитивно приносит SkiaSharp.NativeAssets.Linux 2.88.9, в то время как новые модули используют 4.159.0. В сборке одновременно присутствовали два пакета с одинаковым libSkiaSharp.so.

## Исправление
В App.csproj явно закреплён managed SkiaSharp 4.159.0 и SkiaSharp.NativeAssets.Linux.NoDependencies 4.159.0. Устаревший пакет Linux 2.88.9 исключён через ExcludeAssets=all. Проверено, что NuGet создаёт только placeholder _._ для старого пакета; хэш libSkiaSharp.so совпадает с библиотекой 4.159.0. Системные библиотеки не менялись.

## Проверка на MOS Desktop 12
- Старый RPM 1.3.4 распакован в временный каталог, точная исходная ошибка ABI 88.1 воспроизведена.
- Новый RPM 1.3.5 собран штатным rpmbuild на MOS, digests OK. Распакован отдельно, запуск через usr/bin/dno-scan открыл настоящее окно DNO.Scan (X11 _NET_WM_NAME). 11 секунд работы без ошибок, завершение тестовым таймером.
- Хэш извлечённого libSkiaSharp.so: c57d20f142a62d6a2855ff2225af6128b72ac170c8dfed80e42457020343f6cb.
- Проверка обновления rpm -Uvh --test завершилась кодом 0. Установленный ранее DNO.Scan 1.1.0 не изменён.
- Физическое сканирование и OCR на реальном документе не проверялись.

## Сборка
installer/Output/dno-scan-1.3.5-2-rosa2021.1.x86_64.rpm
SHA256: f69acad96dd601fcbf296f2a12c93fef7333c36a3a79294920c49620d5d3dcc6

Установка: sudo dnf install ./dno-scan-1.3.5-2-rosa2021.1.x86_64.rpm

## Windows 1.3.5
- Пересобраны EXE и установщик с номером 1.3.5, версия EXE 1.3.5.0. Сохранились NAPS2.Worker и OCR.
- Запуск на Windows: окно DNO.Scan открывается, нативная библиотека SkiaSharp 4.159.0 подтверждена по SHA256, штатное завершение с кодом 0. Повторная установка поверх прежней версии и физический сканер не проверялись.
- Файлы установщика и портативного комплекта лежат в installer/Output, контрольные суммы SHA256SUMS-1.3.5.txt.

## Обновление оформления 25.12.2026
- Утверждён новый значок: открытая крышка сканера, документ и зелёный луч. Единая графика для окна приложения, EXE, установщика и ярлыков.
- Иконки PNG/ICO обновлены, EXE содержит собственный многоразмерный ICO. Версия 1.3.5 сохранена.
- Проверены запуск и закрытие Windows, запуск из нового RPM на ROSA (X11 _NET_WM_ICON 128x128, правильный ABI SkiaSharp 159), целостность RPM и ZIP.
- Актуальные контрольные суммы: installer/Output/SHA256SUMS-1.3.5.txt.
- RPM revision 2: KDE desktop launcher uses a new versioned icon name; installation over revision 1 and actual desktop shortcut verified on ROSA. Windows unchanged.
