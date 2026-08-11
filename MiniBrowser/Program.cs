using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MiniBrowser;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new BrowserForm());
    }
}

/// <summary>
/// Мини-браузер для сайтов на Russian Trusted CA.
/// *.cer читаются только в память процесса и НЕ ставятся в Windows.
/// WebView2 ходит на сайт напрямую (реальный origin), а ошибки TLS
/// для allowlist-доменов принимаются через ServerCertificateErrorDetected.
/// </summary>
public class BrowserForm : Form
{
    private enum LoadState
    {
        Idle,
        Initializing,
        Loading,
        Loaded,
        Blocked,
        Error
    }

    private readonly TextBox _urlBox = new();
    private readonly Button _goButton = new();
    private readonly Button _backButton = new();
    private readonly Button _forwardButton = new();
    private readonly Button _homeButton = new();
    private readonly Button _reloadButton = new();
    private readonly WebView2 _webView = new();
    private readonly Label _statusLabel = new();
    private readonly Panel _headerPanel = new();

    private readonly HashSet<string> _trustedDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gosuslugi.ru",
        "sberbank.ru",
        "sberbank.com",
        "online.sberbank.ru",
        "alfabank.ru",
        "tinkoff.ru",
        "tbank.ru",
        "vtb.ru",
        "bankofrussia.ru",
        "cbr.ru",
        "nalog.gov.ru",
        "mos.ru",
        "rkn.gov.ru",
        "example.com"
    };

    // CDN / антибот / аналитика, без которых тяжёлые сайты часто не поднимаются.
    private readonly HashSet<string> _resourceAllowSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "sberdevices.ru",
        "sberbank.ru",
        "sberbank.com",
        "tbank.ru",
        "tinkoff.ru",
        "alfabank.ru",
        "vtb.ru",
        "gosuslugi.ru",
        "cbr.ru",
        "mos.ru",
        "nalog.gov.ru",
        "yastatic.net",
        "yandex.ru",
        "yandex.net",
        "ya.ru",
        "mail.ru",
        "vk.com",
        "userapi.com",
        "mycdn.me",
        "okcdn.ru",
        "cdnjs.cloudflare.com",
        "googleapis.com",
        "gstatic.com",
        "google.com",
        "gvt1.com",
        "doubleclick.net"
    };

    private Dictionary<string, List<string>> _certificateMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<X509Certificate2> _localRoots = new();
    private readonly HashSet<string> _localRootThumbprints = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _certificateConfigPath = GetDefaultCertificateConfigPath();
    private readonly string _projectRoot = GetProjectRoot();

    private readonly List<string> _history = new();
    private int _historyIndex = -1;
    private LoadState _loadState = LoadState.Idle;
    private int _tlsBypassCount;

    public BrowserForm()
    {
        Text = "Mini Browser — Russian Trusted CA (локально)";
        Width = 1180;
        Height = 780;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(18, 24, 39);
        ForeColor = Color.White;
        MinimumSize = new Size(800, 500);

        _headerPanel.Dock = DockStyle.Top;
        _headerPanel.Height = 90;
        _headerPanel.BackColor = Color.FromArgb(33, 44, 66);
        _headerPanel.Padding = new Padding(12);

        ConfigureNavButton(_backButton, "◀", Color.FromArgb(255, 102, 102));
        _backButton.Click += async (_, _) => await GoBackAsync();

        ConfigureNavButton(_forwardButton, "▶", Color.FromArgb(80, 184, 255));
        _forwardButton.Click += async (_, _) => await GoForwardAsync();

        ConfigureNavButton(_reloadButton, "↻", Color.FromArgb(155, 89, 182));
        _reloadButton.Click += async (_, _) => await LoadPageAsync(addToHistory: false);

        ConfigureNavButton(_homeButton, "⌂", Color.FromArgb(255, 193, 7));
        _homeButton.Click += async (_, _) => await OpenHomeAsync();

        _urlBox.Width = 680;
        _urlBox.Height = 34;
        _urlBox.Text = "https://www.sberbank.ru";
        _urlBox.Font = new Font("Segoe UI", 11f);
        _urlBox.BorderStyle = BorderStyle.FixedSingle;
        _urlBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await LoadPageAsync();
            }
        };

        _goButton.Text = "Открыть";
        _goButton.Width = 100;
        _goButton.Height = 34;
        _goButton.FlatStyle = FlatStyle.Flat;
        _goButton.FlatAppearance.BorderSize = 0;
        _goButton.BackColor = Color.FromArgb(46, 204, 113);
        _goButton.ForeColor = Color.White;
        _goButton.Click += async (_, _) => await LoadPageAsync();

        _webView.Dock = DockStyle.Fill;
        _webView.NavigationStarting += OnNavigationStarting;
        _webView.SourceChanged += (_, _) =>
        {
            try
            {
                if (_webView.Source is not null && !string.IsNullOrWhiteSpace(_webView.Source.AbsoluteUri)
                    && !_webView.Source.AbsoluteUri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
                    && !_webView.Source.AbsoluteUri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    _urlBox.Text = _webView.Source.AbsoluteUri;
                }
            }
            catch
            {
            }
        };
        _webView.NavigationCompleted += OnNavigationCompleted;

        _statusLabel.AutoSize = false;
        _statusLabel.Height = 28;
        _statusLabel.Dock = DockStyle.Bottom;
        _statusLabel.Font = new Font("Segoe UI", 9.5f);
        _statusLabel.Padding = new Padding(10, 4, 10, 4);
        _statusLabel.BackColor = Color.FromArgb(15, 23, 42);
        _statusLabel.ForeColor = Color.FromArgb(203, 213, 225);
        _statusLabel.Text = "Инициализация...";

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(33, 44, 66),
            Padding = new Padding(8),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        layout.Controls.Add(_backButton);
        layout.Controls.Add(_forwardButton);
        layout.Controls.Add(_reloadButton);
        layout.Controls.Add(_homeButton);
        layout.Controls.Add(_urlBox);
        layout.Controls.Add(_goButton);
        _headerPanel.Controls.Add(layout);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(_headerPanel, 0, 0);

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(18, 24, 39) };
        body.Controls.Add(_webView);
        body.Controls.Add(_statusLabel);
        root.Controls.Add(body, 0, 1);
        Controls.Add(root);

        _certificateMap = LoadCertificateMapFromFile(_certificateConfigPath);
        LoadLocalRootCertificates();

        Shown += async (_, _) => await InitializeAsync();
    }

    private static void ConfigureNavButton(Button button, string text, Color backColor)
    {
        button.Text = text;
        button.Width = 42;
        button.Height = 34;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = backColor;
        button.ForeColor = Color.White;
        button.Margin = new Padding(0, 0, 6, 0);
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Uri) || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri))
        {
            return;
        }

        if (uri.Scheme is "about" or "data" or "javascript")
        {
            return;
        }

        // Навигация документа — только allowlist (банки/госсайты).
        if (!IsTrustedDomain(uri.Host))
        {
            e.Cancel = true;
            ShowBlockedPage(uri.Host);
            UpdateStatus("Доступ запрещён: " + uri.Host, LoadState.Blocked);
            return;
        }

        _urlBox.Text = uri.ToString();
        UpdateStatus("Загрузка " + uri.Host + "...", LoadState.Loading);
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_loadState is LoadState.Blocked or LoadState.Error)
        {
            return;
        }

        if (e.IsSuccess)
        {
            var tls = _tlsBypassCount > 0 ? " · TLS bypass: " + _tlsBypassCount : string.Empty;
            UpdateStatus("Готово" + tls + " · CA в store Windows не ставились", LoadState.Loaded);
            return;
        }

        // Certificate errors handled asynchronously via ServerCertificateErrorDetected;
        // WebView2 may first report NavigationCompleted as failed.
        if (IsCertificateWebError(e.WebErrorStatus))
        {
            UpdateStatus("Проверка TLS (" + e.WebErrorStatus + ")...", LoadState.Loading);
            return;
        }

        if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
        {
            return;
        }

        UpdateStatus("Ошибка навигации: " + e.WebErrorStatus, LoadState.Error);
    }

    private async Task InitializeAsync()
    {
        UpdateStatus("Инициализация WebView2...", LoadState.Initializing);

        try
        {
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MiniBrowser",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            // Изолированный профиль: без расширений пользователя Edge и без системных proxy-хуков UI.
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
            await _webView.EnsureCoreWebView2Async(environment);
            ApplyWebViewSettings();
            WireCertificateHandling();

            var certInfo = _localRoots.Count > 0
                ? "локальных CA: " + _localRoots.Count
                : "CA не найдены (положите *.cer в корень проекта)";
            UpdateStatus("WebView2 готов · " + certInfo + " · прямая HTTPS-навигация", LoadState.Loaded);
            await OpenHomeAsync();
        }
        catch (Exception ex)
        {
            ShowErrorPage("Не удалось инициализировать WebView2: " + ex.Message +
                          "\n\nУстановите Microsoft Edge WebView2 Runtime.");
            UpdateStatus("Ошибка инициализации WebView2", LoadState.Error);
        }
    }

    private void ApplyWebViewSettings()
    {
        if (_webView.CoreWebView2 is null)
        {
            return;
        }

        var settings = _webView.CoreWebView2.Settings;
        settings.IsScriptEnabled = true;
        settings.AreDefaultScriptDialogsEnabled = true;
        settings.IsWebMessageEnabled = true;
        settings.AreDevToolsEnabled = true;
        settings.IsStatusBarEnabled = true;
        settings.AreDefaultContextMenusEnabled = true;
        settings.IsZoomControlEnabled = true;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;

        try
        {
            // Скрываем automation-флаги, которые часто триггерят антибот.
            settings.AreBrowserAcceleratorKeysEnabled = true;
        }
        catch
        {
        }
    }

    private void WireCertificateHandling()
    {
        if (_webView.CoreWebView2 is null)
        {
            return;
        }

        // Главный путь: реальный origin сайта + принятие TLS-ошибок только для allowlist.
        _webView.CoreWebView2.ServerCertificateErrorDetected += OnServerCertificateErrorDetected;

        // Блокируем явный уход документа на чужие домены, но не режем CDN-ресурсы.
        _webView.CoreWebView2.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && IsTrustedDomain(uri.Host))
            {
                _urlBox.Text = uri.ToString();
                _ = LoadPageAsync();
            }
            else if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var blocked))
            {
                ShowBlockedPage(blocked.Host);
            }
        };
    }

    private void OnServerCertificateErrorDetected(object? sender, CoreWebView2ServerCertificateErrorDetectedEventArgs e)
    {
        // AlwaysAllow кэшируется на host+cert в рамках сессии WebView2.
        if (!Uri.TryCreate(e.RequestUri, UriKind.Absolute, out var uri))
        {
            e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
            return;
        }

        if (!IsTrustedDomain(uri.Host) && !IsAllowedResourceHost(uri.Host))
        {
            e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
            UpdateStatus("TLS отклонён для " + uri.Host, LoadState.Blocked);
            return;
        }

        // Предпочитаем AlwaysAllow только если есть локальные CA или host в allowlist навигации.
        // Для CDN с «нормальным» cert событие обычно не приходит.
        if (ShouldBypassTlsForHost(uri.Host, e))
        {
            e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
            _tlsBypassCount++;
            UpdateStatus("TLS accepted for " + uri.Host + " (" + e.ErrorStatus + ") · bypass #" + _tlsBypassCount, LoadState.Loading);
            return;
        }

        e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
        UpdateStatus("TLS отклонён: " + uri.Host + " / " + e.ErrorStatus, LoadState.Error);
    }

    private bool ShouldBypassTlsForHost(string host, CoreWebView2ServerCertificateErrorDetectedEventArgs e)
    {
        if (IsTrustedDomain(host))
        {
            return true;
        }

        if (!IsAllowedResourceHost(host))
        {
            return false;
        }

        // Для вспомогательных хостов — только если цепочка похожа на наши локальные CA.
        try
        {
            var pem = e.ServerCertificate?.ToPemEncoding();
            if (string.IsNullOrWhiteSpace(pem))
            {
                return _localRoots.Count > 0;
            }

            using var serverCert = X509Certificate2.CreateFromPem(pem);
            foreach (var root in _localRoots)
            {
                if (TryValidateAgainstConfiguredRoot(serverCert, root))
                {
                    return true;
                }
            }

            // Issuer hint
            var issuer = serverCert.Issuer ?? string.Empty;
            if (issuer.Contains("Russian Trusted", StringComparison.OrdinalIgnoreCase)
                || issuer.Contains("Минцифры", StringComparison.OrdinalIgnoreCase)
                || issuer.Contains("Minicifry", StringComparison.OrdinalIgnoreCase)
                || issuer.Contains("Ministry of Digital", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        catch
        {
            return IsTrustedDomain(host);
        }

        return false;
    }

    private async Task OpenHomeAsync()
    {
        _urlBox.Text = "https://www.sberbank.ru";
        await LoadPageAsync();
    }

    private async Task GoBackAsync()
    {
        if (_webView.CoreWebView2 is not null && _webView.CoreWebView2.CanGoBack)
        {
            _webView.CoreWebView2.GoBack();
            return;
        }

        if (_historyIndex > 0)
        {
            _historyIndex--;
            _urlBox.Text = _history[_historyIndex];
            await LoadPageAsync(addToHistory: false);
        }
    }

    private async Task GoForwardAsync()
    {
        if (_webView.CoreWebView2 is not null && _webView.CoreWebView2.CanGoForward)
        {
            _webView.CoreWebView2.GoForward();
            return;
        }

        if (_historyIndex >= 0 && _historyIndex < _history.Count - 1)
        {
            _historyIndex++;
            _urlBox.Text = _history[_historyIndex];
            await LoadPageAsync(addToHistory: false);
        }
    }

    private async Task LoadPageAsync(bool addToHistory = true)
    {
        if (_webView.CoreWebView2 is null)
        {
            UpdateStatus("WebView2 ещё не готов", LoadState.Error);
            return;
        }

        var url = NormalizeUrl(_urlBox.Text);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            ShowErrorPage("Неверный URL");
            UpdateStatus("Ошибка ввода", LoadState.Error);
            return;
        }

        if (!IsTrustedDomain(uri.Host))
        {
            ShowBlockedPage(uri.Host);
            UpdateStatus("Доступ запрещён: " + uri.Host, LoadState.Blocked);
            return;
        }

        if (addToHistory)
        {
            if (_historyIndex < _history.Count - 1)
            {
                _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            }

            if (_history.Count == 0 || !string.Equals(_history[^1], url, StringComparison.Ordinal))
            {
                _history.Add(url);
            }

            _historyIndex = _history.Count - 1;
        }

        _urlBox.Text = url;
        UpdateStatus("Открываю " + uri.Host + " (прямой HTTPS)...", LoadState.Loading);

        try
        {
            // Прямая навигация: origin = sberbank.ru, TSPD/cookies/CORS работают как в обычном браузере.
            _webView.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            ShowErrorPage("Не удалось открыть страницу: " + ex.Message);
            UpdateStatus("Ошибка загрузки", LoadState.Error);
        }

        await Task.CompletedTask;
    }

    private void ShowBlockedPage(string host)
    {
        var domains = string.Join(", ", _trustedDomains.OrderBy(x => x));
        var html =
            "<html><body style='font-family:Segoe UI;padding:24px;background:#111827;color:#f9fafb;'>" +
            "<h2>Доступ запрещён</h2>" +
            "<p>Домен <b>" + WebUtility.HtmlEncode(host) + "</b> не входит в allowlist мини-браузера.</p>" +
            "<p>Разрешены: " + WebUtility.HtmlEncode(domains) + "</p>" +
            "<p style='color:#94a3b8'>TLS-исключения выдаются только для allowlist, сертификаты в Windows не ставятся.</p>" +
            "</body></html>";
        if (_webView.CoreWebView2 is not null)
        {
            _webView.NavigateToString(html);
        }
    }

    private void ShowErrorPage(string message)
    {
        var html =
            "<html><body style='font-family:Segoe UI;padding:24px;background:#111827;color:#f9fafb;'>" +
            "<h2>Ошибка</h2>" +
            "<p>" + WebUtility.HtmlEncode(message) + "</p>" +
            "</body></html>";
        if (_webView.CoreWebView2 is not null)
        {
            _webView.NavigateToString(html);
        }
    }

    private void UpdateStatus(string text, LoadState state)
    {
        _loadState = state;
        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(() => _statusLabel.Text = text);
        }
        else
        {
            _statusLabel.Text = text;
        }
    }

    private void LoadLocalRootCertificates()
    {
        _localRoots.Clear();
        _localRootThumbprints.Clear();

        foreach (var file in DiscoverCertificateFiles(_projectRoot)
                     .Concat(DiscoverCertificateFiles(Directory.GetCurrentDirectory()))
                     .Concat(DiscoverCertificateFiles(AppContext.BaseDirectory))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cert = LoadCertificateFromFile(file);
            if (cert is null)
            {
                continue;
            }

            if (_localRootThumbprints.Add(cert.Thumbprint))
            {
                _localRoots.Add(cert);
            }
        }

        foreach (var paths in _certificateMap.Values)
        {
            foreach (var path in paths)
            {
                var cert = LoadCertificateFromFile(path);
                if (cert is null)
                {
                    continue;
                }

                if (_localRootThumbprints.Add(cert.Thumbprint))
                {
                    _localRoots.Add(cert);
                }
            }
        }
    }

    // --- test surface (совместимость с MiniBrowser.Tests) ---

    public bool IsTrustedDomainForTest(string input) => IsTrustedDomain(input);

    public bool ShouldInterceptRequestForTest(string input) =>
        Uri.TryCreate(input, UriKind.Absolute, out var uri) && ShouldInterceptRequest(uri);

    public string GetContentTypeForTest(string input) =>
        Uri.TryCreate(input, UriKind.Absolute, out var uri)
            ? GetContentTypeForUri(uri)
            : "application/octet-stream";

    public static List<string> DiscoverCertificateFilesForTest(string directory) =>
        DiscoverCertificateFiles(directory);

    public static X509Certificate2? LoadCertificateFromFileForTest(string path) =>
        LoadCertificateFromFile(path);

    public static string NormalizeUrlForTest(string input) => NormalizeUrl(input);

    public static Dictionary<string, List<string>> LoadCertificateMapFromFileForTest(string path) =>
        LoadCertificateMapFromFile(path);

    public static string RewriteHtmlForProxyForTest(string html, string proxyBaseUrl, string targetUrl) =>
        RewriteHtmlForProxy(html, proxyBaseUrl, targetUrl);

    public static string PrepareHtmlForDisplayForTest(string html, string targetUrl) =>
        PrepareHtmlForDisplay(html, targetUrl);

    public int GetLoadedRootCountForTest() => _localRoots.Count;

    private bool IsTrustedDomain(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        var candidateHost = host;
        if (Uri.TryCreate(host, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme is "about" or "data" or "javascript")
            {
                return true;
            }

            candidateHost = uri.Host;
        }

        return MatchesHostSuffix(candidateHost, _trustedDomains);
    }

    private bool IsAllowedResourceHost(string host) =>
        MatchesHostSuffix(host, _resourceAllowSuffixes) || IsTrustedDomain(host);

    private static bool MatchesHostSuffix(string host, IEnumerable<string> suffixes)
    {
        return suffixes.Any(domain =>
            host.Equals(domain, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
    }

    private bool ShouldInterceptRequest(Uri requestUri)
    {
        // Раньше использовалось прокси-перехватом; API оставлено для тестов.
        if (requestUri.Scheme is not ("http" or "https"))
        {
            return false;
        }

        return IsTrustedDomain(requestUri.Host) || IsAllowedResourceHost(requestUri.Host);
    }

    private static bool IsCertificateWebError(CoreWebView2WebErrorStatus status) =>
        status is CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect
            or CoreWebView2WebErrorStatus.CertificateExpired
            or CoreWebView2WebErrorStatus.ClientCertificateContainsErrors
            or CoreWebView2WebErrorStatus.CertificateRevoked
            or CoreWebView2WebErrorStatus.CertificateIsInvalid;

    private static Dictionary<string, List<string>> LoadCertificateMapFromFile(string path)
    {
        if (!File.Exists(path))
        {
            return new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var json = File.ReadAllText(path);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var root = JsonSerializer.Deserialize<CertificateMapConfig>(json, options);
            return root?.Domains ?? new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string GetDefaultCertificateConfigPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "cert-map.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "cert-map.json"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "cert-map.json")
        };

        return candidates.FirstOrDefault(File.Exists)
               ?? Path.Combine(AppContext.BaseDirectory, "cert-map.json");
    }

    private static List<string> DiscoverCertificateFiles(string root)
    {
        if (!Directory.Exists(root))
        {
            return new List<string>();
        }

        var top = Directory.EnumerateFiles(root, "*.cer", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(root, "*.crt", SearchOption.TopDirectoryOnly));

        var certsDir = Path.Combine(root, "certs");
        IEnumerable<string> nested = Array.Empty<string>();
        if (Directory.Exists(certsDir))
        {
            nested = Directory.EnumerateFiles(certsDir, "*.cer", SearchOption.AllDirectories)
                .Concat(Directory.EnumerateFiles(certsDir, "*.crt", SearchOption.AllDirectories));
        }

        return top.Concat(nested)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string GetProjectRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var hasCer = Directory.EnumerateFiles(current.FullName, "*.cer", SearchOption.TopDirectoryOnly).Any();
            var hasMap = File.Exists(Path.Combine(current.FullName, "cert-map.json"));
            if (hasCer || hasMap)
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    private static X509Certificate2? LoadCertificateFromFile(string certificatePath)
    {
        if (string.IsNullOrWhiteSpace(certificatePath))
        {
            return null;
        }

        try
        {
            var candidates = new List<string>();
            if (!Path.IsPathRooted(certificatePath))
            {
                candidates.Add(Path.Combine(AppContext.BaseDirectory, certificatePath));
                candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), certificatePath));
                candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", certificatePath)));
            }
            else
            {
                candidates.Add(certificatePath);
            }

            foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }

                var raw = File.ReadAllText(candidate);
                if (raw.Contains("BEGIN CERTIFICATE", StringComparison.OrdinalIgnoreCase))
                {
                    return X509Certificate2.CreateFromPem(raw);
                }

                return new X509Certificate2(candidate);
            }

            return null;
        }
        catch
        {
            try
            {
                if (File.Exists(certificatePath))
                {
                    return new X509Certificate2(File.ReadAllBytes(certificatePath));
                }
            }
            catch
            {
            }

            return null;
        }
    }

    private static bool TryValidateAgainstConfiguredRoot(
        X509Certificate2 serverCertificate,
        X509Certificate2 configuredRoot)
    {
        try
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Clear();
            chain.ChainPolicy.CustomTrustStore.Add(configuredRoot);
            return chain.Build(serverCertificate);
        }
        catch
        {
            return false;
        }
    }

    private static string GetContentTypeForUri(Uri uri)
    {
        var extension = Path.GetExtension(uri.AbsolutePath);
        return extension.ToLowerInvariant() switch
        {
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".mjs" => "application/javascript; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".svg" => "image/svg+xml",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".ico" => "image/x-icon",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            _ => "text/html; charset=utf-8"
        };
    }

    // Оставлены для unit-тестов / совместимости; в runtime-прокси больше не используется.
    private static string RewriteHtmlForProxy(string html, string proxyBaseUrl, string targetUrl)
    {
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var targetUri))
        {
            return html;
        }

        html = PrepareHtmlForDisplay(html, targetUrl);

        string RewriteUrl(string value)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("#", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("blob:", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }

            if (value.StartsWith("//", StringComparison.Ordinal))
            {
                value = targetUri.Scheme + ":" + value;
            }

            if (!Uri.TryCreate(value, UriKind.Absolute, out var absolute))
            {
                absolute = new Uri(targetUri, value);
            }

            if (absolute.Scheme is not ("http" or "https"))
            {
                return value;
            }

            return proxyBaseUrl + "proxy?target=" + Uri.EscapeDataString(absolute.ToString());
        }

        var rewritten = Regex.Replace(
            html,
            "(?i)\\b(src|href|action|poster|data-src)\\s*=\\s*([\"'])(.*?)\\2",
            match =>
            {
                var attribute = match.Groups[1].Value;
                var quote = match.Groups[2].Value;
                var value = match.Groups[3].Value;
                return attribute + "=" + quote + RewriteUrl(value) + quote;
            });

        return rewritten;
    }

    private static string PrepareHtmlForDisplay(string html, string targetUrl)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            html = "<html><body style='font-family:Segoe UI;padding:24px;background:#111827;color:#f9fafb;'>" +
                   "<h2>Содержимое страницы не получено</h2>" +
                   "<p>Сайт ответил, но HTML пустой.</p></body></html>";
        }

        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var targetUri))
        {
            return html;
        }

        if (html.Contains("<base", StringComparison.OrdinalIgnoreCase))
        {
            return html;
        }

        var baseHref = targetUri.Scheme + "://" + targetUri.Authority + "/";
        var baseTag = "<base href=\"" + baseHref + "\" />";
        if (html.Contains("<head", StringComparison.OrdinalIgnoreCase))
        {
            return Regex.Replace(html, "<head([^>]*)>", "<head$1>" + baseTag, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        }

        return "<html><head>" + baseTag + "</head><body>" + html + "</body></html>";
    }

    private static string NormalizeUrl(string input)
    {
        var trimmed = input.Trim();
        if (trimmed.Length == 0)
        {
            return "https://www.sberbank.ru";
        }

        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return "https://" + trimmed;
    }

    private sealed class CertificateMapConfig
    {
        public Dictionary<string, List<string>> Domains { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
