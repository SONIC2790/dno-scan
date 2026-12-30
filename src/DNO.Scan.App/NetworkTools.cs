using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DNO.Scan.Core;

namespace DNO.Scan.App;

public partial class MainWindow
{
    private CancellationTokenSource? _server;
    private Task? _serverTask;
    private string? _pairing;
    private static readonly string SharedPath = Path.Combine(ScanJournal.Root,"shared.txt");

    private async Task RunServer(ScanServer server, ScanProfile profile, CancellationToken token)
    {
        try
        {
            using (server)
            using (var service = new ScanService())
                await server.ServeAsync(ct => ScanServer.Encode(service,profile,ct),profile.Dpi,token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { ScanJournal.Record("Сервер остановлен · " + ex.Message); }
        finally { _pairing = null; }
    }

    private Control CreateNetworkTab(SettingsWindow win, Action<IAsyncEnumerable<ScannedPage>> startScan)
    {
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
        message.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
                message.IsVisible = !string.IsNullOrWhiteSpace(message.Text);
        };
        var tabs = new TabControl { Classes = { "compact" } };
        StackPanel Tab(string name)
        {
            var content = new StackPanel { Spacing = 9, Margin = new Thickness(0,8,0,0) };
            tabs.Items.Add(new TabItem { Header = name, Content = content });
            return content;
        }
        static TextBlock Note(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap };
        static TextBox Field(string hint, string? value = null) => new() { Watermark = hint, Text = value };
        Button Run(string label, Func<Task> action) => ActionButton(label,action,message);
        var devices = Tab("Сканеры");
        var found = new ListBox { Height = 220 };
        devices.Children.Add(Note("Поиск eSCL / AirScan в локальной сети. Выбранное устройство можно назначить текущему профилю."));
        List<ScannerInfo> scanners = new();
        var searching = new ProgressBar { Height = 4, IsIndeterminate = true, IsVisible = false };
        devices.Children.Add(Run("Найти сканеры",async () =>
        {
            message.Text = "Поиск устройств…";
            searching.IsVisible = true;
            try { scanners = await _service.GetScannersAsync(ScanDriver.Escl); }
            finally { searching.IsVisible = false; }
            found.ItemsSource = scanners.Select(d => d.Name).ToList();
            message.Text = $"Найдено: {scanners.Count}";
        }));
        devices.Children.Add(searching);
        devices.Children.Add(found);
        devices.Children.Add(Run("Состояние",async () =>
        {
            if (found.SelectedIndex >= 0)
                message.Text = await _service.StatusAsync(ScanDriver.Escl,scanners[found.SelectedIndex].Id);
        }));
        devices.Children.Add(Run("Назначить текущему профилю",() =>
        {
            if (found.SelectedIndex >= 0)
            {
                var profile = win.AssignNetworkScanner(scanners[found.SelectedIndex]);
                message.Text = $"Выбран {profile.DeviceName} · {profile.Name}";
            }
            return Task.CompletedTask;
        }));

        var transfer = Tab("Передача");
        var files = _lastFiles.ToArray();
        var summary = Note(string.Join(Environment.NewLine,files));
        transfer.Children.Add(Run("Выбрать файлы…",async () =>
        {
            var pick = await win.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true });
            if (pick.Count == 0) return;
            files = pick.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
            summary.Text = string.Join(Environment.NewLine,files);
        }));
        transfer.Children.Add(new ScrollViewer { MaxHeight = 90, Content = summary });
        var login = Field("Логин");
        var password = Field("Пароль на время работы окна");
        password.PasswordChar = '●';
        var web = Field("https://сервер/папка/");
        var smtp = Field("SMTP-сервер · STARTTLS");
        var smtpPort = Field("Порт", "587");
        var from = Field("Адрес отправителя");
        var to = Field("Адрес получателя");
        var subject = Field("Тема","Сканированные документы");
        transfer.Children.Add(Note("Для SMB укажите в основном окне путь \\\\сервер\\папка или подключённую сетевую папку Linux."));
        transfer.Children.Add(login); transfer.Children.Add(password);
        transfer.Children.Add(web);
        void Check()
        {
            if (files.Length == 0 || !files.All(File.Exists)) throw new IOException("Выберите существующие файлы.");
            message.Text = "Передача…";
        }
        transfer.Children.Add(Run("Загрузить на WebDAV",async () =>
        {
            Check();
            var uri = new Uri((web.Text ?? "").TrimEnd('/')+"/");
            if (uri.Scheme != "https" || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "")
                throw new ArgumentException("Укажите HTTPS-адрес папки без пароля.");
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            if (!string.IsNullOrEmpty(login.Text))
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes($"{login.Text}:{password.Text}")));
            client.DefaultRequestHeaders.IfNoneMatch.Add(EntityTagHeaderValue.Any);
            foreach (var file in files)
            {
                using var content = new StreamContent(File.OpenRead(file));
                using var response = await client.PutAsync(new Uri(uri,Uri.EscapeDataString(Path.GetFileName(file))),content);
                response.EnsureSuccessStatusCode();
            }
            message.Text = "Файлы загружены на WebDAV.";
        }));
        foreach (var field in new[]{ smtp,smtpPort,from,to,subject }) transfer.Children.Add(field);
        transfer.Children.Add(Run("Отправить письмо с выбранными файлами",async () =>
        {
            Check();
            using var mail = new MailMessage(from.Text!,to.Text!,subject.Text,"");
            foreach (var file in files) mail.Attachments.Add(new Attachment(file));
            using var client = new SmtpClient(smtp.Text,int.Parse(smtpPort.Text!)) { EnableSsl = true };
            if (!string.IsNullOrEmpty(login.Text)) client.Credentials = new NetworkCredential(login.Text,password.Text);
            await client.SendMailAsync(mail);
            message.Text = "Письмо отправлено.";
        }));

        var profiles = Tab("Общие профили");
        var path = Field("Путь к общему файлу JSON");
        try { if (File.Exists(SharedPath)) path.Text = File.ReadAllText(SharedPath); }
        catch (Exception ex) { message.Text = ex.Message; }
        profiles.Children.Add(Note("Общие профили читаются из JSON при запуске. Создайте новый файл в доступной сотрудникам папке. Изменения общих профилей действуют только до перезагрузки."));
        profiles.Children.Add(path);
        profiles.Children.Add(Run("Создать файл из локальных профилей…",async () =>
        {
            var dest = await win.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                { SuggestedFileName = "DNO.Scan-profiles.json", DefaultExtension = "json" });
            if (dest?.TryGetLocalPath() is not { } target) return;
            if (File.Exists(target)) throw new IOException("Выберите новое имя файла.");
            ProfileStore.Save(target,_profiles.Where(p => !p.Shared));
            path.Text = target;
            message.Text = "Файл создан.";
        }));
        profiles.Children.Add(Run("Подключить или обновить",() =>
        {
            if (!File.Exists(path.Text)) throw new FileNotFoundException("Общий файл не найден.");
            var list = ProfileStore.ReadShared(path.Text);
            File.WriteAllText(SharedPath,path.Text);
            win.ReplaceSharedProfiles(list);
            message.Text = $"Подключено профилей: {list.Count}";
            return Task.CompletedTask;
        }));
        profiles.Children.Add(Run("Отключить",() =>
        {
            File.Delete(SharedPath); path.Text = ""; win.ReplaceSharedProfiles([]); message.Text = "Общие профили отключены.";
            return Task.CompletedTask;
        }));

        var server = Tab("DNO.Scan Server");
        var addresses = new ComboBox { ItemsSource = new[] { IPAddress.Loopback }, SelectedIndex = 0 };
        server.AttachedToVisualTree += (_, _) =>
        {
            try
            {
                var selected = addresses.SelectedItem;
                addresses.ItemsSource = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
                    .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
                    .Select(address => address.Address)
                    .Where(address => address.AddressFamily == AddressFamily.InterNetwork)
                    .Append(IPAddress.Loopback).Distinct().ToList();
                addresses.SelectedItem = selected;
                if (addresses.SelectedIndex < 0) addresses.SelectedIndex = 0;
            }
            catch (NetworkInformationException ex) { message.Text = ex.Message; }
        };
        var port = Field("Порт","8965");
        var key = Field("Код появится после запуска",_pairing);
        key.IsReadOnly = true;
        server.Children.Add(Note("На компьютере со сканером выберите сетевой интерфейс. Код даёт право сканировать через текущий профиль до остановки сервера. Передавайте его только доверенным пользователям."));
        server.Children.Add(addresses); server.Children.Add(port);
        server.Children.Add(new WrapPanel { Children = {
            Run("Запустить",() =>
            {
                if (_serverTask is { IsCompleted:false }) throw new InvalidOperationException("Сервер уже запущен.");
                if (win.SelectedProfile is not { DeviceId: not null } p || p.Driver == ScanDriver.Escl)
                    throw new InvalidOperationException("Выберите профиль с локальным сканером.");
                var listener = new ScanServer((IPAddress)addresses.SelectedItem!,int.Parse(port.Text!));
                _server?.Dispose(); _server = new();
                key.Text = _pairing = listener.Pairing;
                var profile = p.Copy();
                var ct = _server.Token;
                _serverTask = Task.Run(() => RunServer(listener,profile,ct));
                message.Text = $"Запущен {addresses.SelectedItem}:{listener.Port} · {p.DeviceName}";
                return Task.CompletedTask;
            }),
            Run("Копировать код",async () => { if (_pairing != null) await win.Clipboard!.SetTextAsync(_pairing); }),
            Run("Остановить",async () =>
            {
                _server?.Cancel();
                if (_serverTask != null) await _serverTask;
                key.Text = ""; message.Text = "Сервер остановлен.";
            })
        }});
        server.Children.Add(key);
        server.Children.Add(Note("На другом компьютере укажите адрес сервера и тот же порт. Полученные страницы добавятся в открытый документ."));
        var host = Field("IP-адрес или имя сервера");
        var secret = Field("Код доступа");
        secret.PasswordChar = '●';
        server.Children.Add(host); server.Children.Add(secret);
        server.Children.Add(Run("Сканировать с сервера",() =>
        {
            if (!int.TryParse(port.Text,out int n) || n is <1 or >65535 || string.IsNullOrWhiteSpace(host.Text))
                throw new ArgumentException("Проверьте адрес и порт.");
            startScan(ScanServer.Receive(_service, host.Text.Trim(), n, secret.Text ?? ""));
            win.Close();
            return Task.CompletedTask;
        }));
        win.Closed += (_, _) => { password.Text = ""; secret.Text = ""; };
        var scroll = new ScrollViewer
        {
            Content = tabs,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Visible
        };
        DockPanel.SetDock(message, Dock.Bottom);
        return new DockPanel { Margin = new Thickness(18, 6, 18, 12), Children = { message, scroll } };
    }
}
