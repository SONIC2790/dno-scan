# DNO.Scan — RPM для Rosa Linux (mos12).
# Собирается скриптом installer/linux/build-rpm.sh; напрямую:
#   rpmbuild -bb --define "publishdir /abs/путь/к/publish" --define "logodir /abs/путь/к/installer" dno-scan.spec

# Значок в пакет, только если logo.png есть рядом (проверка здесь, а не в скрипте сборки).
%define haslogo %(test -f "%{?logodir}/logo.png" && echo 1)

%global debug_package %{nil}
# Отключаем общий post-install pipeline: он может повредить single-file .NET.
%global __os_install_post %{nil}

Name:           dno-scan
Version:        1.3.9
Release:        3%{?dist}
Summary:        DNO.Scan - document scanning application
License:        Proprietary
Group:          Office
Packager:       DNO-iT
BuildArch:      x86_64

# Self-contained сборка несёт свои .so; автогенерация зависимостей от неё только мешает.
AutoReqProv:    no
# Системные зависимости: сканеры через SANE, графика через X11 и fontconfig.
# Имена пакетов проверить на Rosa: urpmq --whatprovides <имя>.
Requires:       sane-backends
Requires:       fontconfig

%description
DNO.Scan is a desktop application for scanning documents. It supports scan
profiles, page preview, cropping, rotation, PDF/JPG/PNG/TIFF export, and OCR.
Linux scanner backends include SANE and eSCL.

%prep
# Исходники не нужны: публикация собрана заранее.

%build
# Сборка выполнена скриптом build-rpm.sh (dotnet publish).

%install
# Все пути в кавычках: в домашнем каталоге бывают пробелы (например, «Рабочий стол»).
rm -rf "%{buildroot}"
install -d "%{buildroot}%{_prefix}/lib/dno-scan"
for item in "%{publishdir}"/*; do
    case "$(basename "$item")" in
      *.pdb|NAPS2.Worker.exe|_linuxarm|_mac|_macarm|_win32|_win64|_winarm) continue ;;
    esac
    cp -a "$item" "%{buildroot}%{_prefix}/lib/dno-scan/"
done

# Права: все файлы 0644, исполняемые — 0755.
find "%{buildroot}%{_prefix}/lib/dno-scan" -type f -exec chmod 0644 {} +
chmod 0755 "%{buildroot}%{_prefix}/lib/dno-scan/DNO.Scan.App"
chmod 0755 "%{buildroot}%{_prefix}/lib/dno-scan/_linux/tesseract"
# Strip debug symbols from the standalone native Tesseract binary. The .NET
# single-file application is intentionally left untouched.
strip --strip-unneeded "%{buildroot}%{_prefix}/lib/dno-scan/_linux/tesseract"

install -d "%{buildroot}%{_bindir}"
# Относительная ссылка: /usr/bin -> ../lib/dno-scan.
ln -s ../lib/dno-scan/DNO.Scan.App "%{buildroot}%{_bindir}/dno-scan"

install -D -m 0644 "%{_sourcedir}/dno-scan.desktop" "%{buildroot}%{_datadir}/applications/dno-scan.desktop"

# Значок: берём installer/logo.png, если он есть. Если нет — пакет всё равно соберётся без значка.
if [ -f "%{logodir}/logo.png" ]; then
    install -D -m 0644 "%{logodir}/logo.png" "%{buildroot}%{_datadir}/icons/hicolor/256x256/apps/dno-scan.png"
    install -D -m 0644 "%{logodir}/logo.png" "%{buildroot}%{_datadir}/icons/hicolor/512x512/apps/dno-scan-1.3.9.png"
fi

%post
/usr/bin/update-desktop-database -q %{_datadir}/applications >/dev/null 2>&1 || :
/usr/bin/gtk-update-icon-cache -q -t %{_datadir}/icons/hicolor >/dev/null 2>&1 || :

%postun
/usr/bin/update-desktop-database -q %{_datadir}/applications >/dev/null 2>&1 || :
/usr/bin/gtk-update-icon-cache -q -t %{_datadir}/icons/hicolor >/dev/null 2>&1 || :

%clean
rm -rf "%{buildroot}"

%files
%dir %{_prefix}/lib/dno-scan
%{_prefix}/lib/dno-scan/*
%{_bindir}/dno-scan
%{_datadir}/applications/dno-scan.desktop
%if 0%{?haslogo}
%{_datadir}/icons/hicolor/256x256/apps/dno-scan.png
%{_datadir}/icons/hicolor/512x512/apps/dno-scan-1.3.9.png
%endif
