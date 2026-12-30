using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Xml.Linq;
using Path = System.IO.Path;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DeepSeekBalance
{
    internal static class AppTypography
    {
        private static readonly string[] PreferredFamilies =
        {
            "Adobe 黑体 Std",
            "Adobe 黑体",
            "Adobe 黑体 Std R",
            "Adobe Heiti Std"
        };

        public static readonly FontFamily FontFamily = ResolveFontFamily();

        private static FontFamily ResolveFontFamily()
        {
            foreach (FontFamily family in Fonts.SystemFontFamilies)
            {
                foreach (string preferred in PreferredFamilies)
                {
                    if (family.Source.IndexOf(preferred, StringComparison.OrdinalIgnoreCase) >= 0)
                        return family;

                    foreach (KeyValuePair<System.Windows.Markup.XmlLanguage, string> localizedName in family.FamilyNames)
                    {
                        if (localizedName.Value.IndexOf(preferred, StringComparison.OrdinalIgnoreCase) >= 0)
                            return family;
                    }
                }
            }

            return new FontFamily("Microsoft YaHei UI");
        }
    }

    internal static class WindowDragHelper
    {
        public static void Attach(Window window)
        {
            Attach(window, null);
        }

        public static void Attach(Window window, Func<bool> canDrag)
        {
            window.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed)
                    return;

                if (canDrag != null && !canDrag())
                    return;

                DependencyObject source = e.OriginalSource as DependencyObject;
                if (IsInteractive(source))
                    return;

                try
                {
                    window.DragMove();
                    e.Handled = true;
                }
                catch (InvalidOperationException)
                {
                    // DragMove can fail if the mouse button is released during the event.
                }
            };
        }

        private static bool IsInteractive(DependencyObject source)
        {
            while (source != null)
            {
                if (source is ButtonBase
                    || source is TextBoxBase
                    || source is PasswordBox
                    || source is System.Windows.Documents.Hyperlink)
                {
                    return true;
                }

                source = GetParent(source);
            }

            return false;
        }

        private static DependencyObject GetParent(DependencyObject source)
        {
            var contentElement = source as ContentElement;
            if (contentElement != null)
            {
                DependencyObject parent = ContentOperations.GetParent(contentElement);
                if (parent != null)
                    return parent;

                var frameworkContent = contentElement as FrameworkContentElement;
                return frameworkContent == null ? null : frameworkContent.Parent;
            }

            return VisualTreeHelper.GetParent(source);
        }
    }

    internal static class Program
    {
        internal const string AppTitle = "DeepSeek balance";

        [STAThread]
        internal static void Main(string[] args)
        {
            try
            {
                SetCurrentProcessExplicitAppUserModelID("DeepSeek.Balance.Popup");
            }
            catch
            {
                // Older Windows versions can continue without an explicit app ID.
            }

            try
            {
                StartupRegistration.MigrateLegacyRegistration();
            }
            catch
            {
                // Startup migration is best-effort and must not block the application.
            }

            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\DeepSeekBalancePopup", out createdNew))
            {
                if (!createdNew)
                {
                    BringExistingWindowToFront();
                    return;
                }

                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                }
                catch
                {
                    // The operating system default remains available.
                }

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs exceptionArgs)
                {
                    MessageBox.Show(
                        "程序遇到意外错误：" + exceptionArgs.Exception.Message,
                        AppTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    exceptionArgs.Handled = true;
                };

                bool startMinimized = false;
                if (args != null)
                {
                    foreach (string argument in args)
                    {
                        if (string.Equals(argument, "--startup", StringComparison.OrdinalIgnoreCase))
                        {
                            startMinimized = true;
                            break;
                        }
                    }
                }

                var mainWindow = new MainWindow(startMinimized);
                app.MainWindow = mainWindow;
                app.Run(mainWindow);
            }
        }

        private static void BringExistingWindowToFront()
        {
            IntPtr handle = FindWindow(null, AppTitle);
            if (handle == IntPtr.Zero)
                return;

            ShowWindow(handle, 9);
            SetForegroundWindow(handle);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr windowHandle);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr windowHandle, int command);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    }

    internal static class StartupRegistration
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "DeepSeekBalancePopup";

        private static string ShortcutPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                    "DeepSeek balance.lnk");
            }
        }

        private static string LegacyShortcutPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                    "DeepSeek 余额.lnk");
            }
        }

        public static bool IsEnabled()
        {
            try
            {
                return File.Exists(ShortcutPath);
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(bool enabled)
        {
            if (enabled)
            {
                CreateStartupShortcut();
                DeleteLegacyShortcut();
                RemoveLegacyRegistryValue();
                return;
            }

            if (File.Exists(ShortcutPath))
                File.Delete(ShortcutPath);
            DeleteLegacyShortcut();
            RemoveLegacyRegistryValue();
        }

        public static void MigrateLegacyRegistration()
        {
            try
            {
                if (File.Exists(ShortcutPath))
                {
                    DeleteLegacyShortcut();
                    RemoveLegacyRegistryValue();
                    return;
                }

                if (File.Exists(LegacyShortcutPath))
                {
                    CreateStartupShortcut();
                    DeleteLegacyShortcut();
                    RemoveLegacyRegistryValue();
                    return;
                }

                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null || key.GetValue(ValueName) == null)
                        return;
                }

                CreateStartupShortcut();
                RemoveLegacyRegistryValue();
            }
            catch
            {
                // The existing startup mechanism can remain if migration is unavailable.
            }
        }

        private static void CreateStartupShortcut()
        {
            string executable = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string workingDirectory = Path.GetDirectoryName(executable);
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
                throw new InvalidOperationException("无法创建 Windows 启动快捷方式。");

            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    System.Reflection.BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { ShortcutPath });
                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember(
                    "TargetPath",
                    System.Reflection.BindingFlags.SetProperty,
                    null,
                    shortcut,
                    new object[] { executable });
                shortcutType.InvokeMember(
                    "Arguments",
                    System.Reflection.BindingFlags.SetProperty,
                    null,
                    shortcut,
                    new object[] { "--startup" });
                shortcutType.InvokeMember(
                    "WorkingDirectory",
                    System.Reflection.BindingFlags.SetProperty,
                    null,
                    shortcut,
                    new object[] { workingDirectory });
                shortcutType.InvokeMember(
                    "IconLocation",
                    System.Reflection.BindingFlags.SetProperty,
                    null,
                    shortcut,
                    new object[] { executable + ",0" });
                shortcutType.InvokeMember(
                    "Description",
                    System.Reflection.BindingFlags.SetProperty,
                    null,
                    shortcut,
                    new object[] { "登录 Windows 后在系统托盘运行 DeepSeek balance" });
                shortcutType.InvokeMember(
                    "Save",
                    System.Reflection.BindingFlags.InvokeMethod,
                    null,
                    shortcut,
                    null);
            }
            finally
            {
                if (shortcut != null)
                    Marshal.FinalReleaseComObject(shortcut);
                if (shell != null)
                    Marshal.FinalReleaseComObject(shell);
            }
        }

        private static void RemoveLegacyRegistryValue()
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (key != null)
                    key.DeleteValue(ValueName, false);
            }
        }

        private static void DeleteLegacyShortcut()
        {
            if (File.Exists(LegacyShortcutPath))
                File.Delete(LegacyShortcutPath);
        }
    }

    internal sealed class AppSettings
    {
        private static readonly byte[] Entropy =
            Encoding.UTF8.GetBytes("DeepSeekBalancePopup.Settings.v1");

        public string EncryptedApiKey { get; set; }
        public int RefreshSeconds { get; set; }
        public decimal AlertThreshold { get; set; }
        public bool AlwaysOnTop { get; set; }
        public bool PositionLocked { get; set; }
        public double WindowLeft { get; set; }
        public double WindowTop { get; set; }

        private static string SettingsDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DeepSeekBalancePopup");
            }
        }

        private static string SettingsPath
        {
            get { return Path.Combine(SettingsDirectory, "settings.xml"); }
        }

        public AppSettings()
        {
            RefreshSeconds = 60;
            AlertThreshold = 10m;
            WindowLeft = double.NaN;
            WindowTop = double.NaN;
        }

        public bool HasApiKey
        {
            get { return !string.IsNullOrWhiteSpace(GetApiKey()); }
        }

        public static AppSettings Load()
        {
            var settings = new AppSettings();
            try
            {
                if (!File.Exists(SettingsPath))
                    return settings;

                var document = XDocument.Load(SettingsPath);
                var root = document.Root;
                if (root == null)
                    return settings;

                settings.EncryptedApiKey = ReadString(root, "EncryptedApiKey");

                int seconds;
                if (int.TryParse(ReadString(root, "RefreshSeconds"), out seconds))
                    settings.RefreshSeconds = Math.Max(30, Math.Min(3600, seconds));

                decimal threshold;
                if (decimal.TryParse(
                    ReadString(root, "AlertThreshold"),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out threshold) && threshold >= 0)
                {
                    settings.AlertThreshold = threshold;
                }

                bool alwaysOnTop;
                if (bool.TryParse(ReadString(root, "AlwaysOnTop"), out alwaysOnTop))
                    settings.AlwaysOnTop = alwaysOnTop;

                bool positionLocked;
                if (bool.TryParse(ReadString(root, "PositionLocked"), out positionLocked))
                    settings.PositionLocked = positionLocked;

                double left;
                double top;
                if (double.TryParse(ReadString(root, "WindowLeft"), NumberStyles.Float, CultureInfo.InvariantCulture, out left))
                    settings.WindowLeft = left;
                if (double.TryParse(ReadString(root, "WindowTop"), NumberStyles.Float, CultureInfo.InvariantCulture, out top))
                    settings.WindowTop = top;
            }
            catch
            {
                // A malformed settings file should not prevent the app from starting.
            }

            return settings;
        }

        public void Save()
        {
            Directory.CreateDirectory(SettingsDirectory);
            var document = new XDocument(
                new XElement(
                    "DeepSeekBalanceSettings",
                    new XElement("EncryptedApiKey", EncryptedApiKey ?? string.Empty),
                    new XElement("RefreshSeconds", RefreshSeconds.ToString(CultureInfo.InvariantCulture)),
                    new XElement("AlertThreshold", AlertThreshold.ToString(CultureInfo.InvariantCulture)),
                    new XElement("AlwaysOnTop", AlwaysOnTop.ToString(CultureInfo.InvariantCulture)),
                    new XElement("PositionLocked", PositionLocked.ToString(CultureInfo.InvariantCulture)),
                    new XElement("WindowLeft", WindowLeft.ToString(CultureInfo.InvariantCulture)),
                    new XElement("WindowTop", WindowTop.ToString(CultureInfo.InvariantCulture))));
            document.Save(SettingsPath);
        }

        public string GetApiKey()
        {
            if (string.IsNullOrWhiteSpace(EncryptedApiKey))
                return null;

            try
            {
                byte[] encrypted = Convert.FromBase64String(EncryptedApiKey);
                byte[] clear = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(clear);
            }
            catch
            {
                return null;
            }
        }

        public void SetApiKey(string apiKey)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new ArgumentException("API 密钥不能为空。");

            byte[] clear = Encoding.UTF8.GetBytes(apiKey.Trim());
            byte[] encrypted = ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser);
            EncryptedApiKey = Convert.ToBase64String(encrypted);
        }

        private static string ReadString(XElement root, string name)
        {
            var element = root.Element(name);
            return element == null ? null : element.Value;
        }
    }

    internal sealed class BalanceSnapshot
    {
        public string CurrencyCode { get; set; }
        public decimal TotalBalance { get; set; }
        public decimal GrantedBalance { get; set; }
        public decimal ToppedUpBalance { get; set; }
        public bool IsAvailable { get; set; }
        public DateTime FetchedAt { get; set; }

        public string CurrencySymbol
        {
            get
            {
                if (string.Equals(CurrencyCode, "CNY", StringComparison.OrdinalIgnoreCase))
                    return "¥";
                if (string.Equals(CurrencyCode, "USD", StringComparison.OrdinalIgnoreCase))
                    return "$";
                return CurrencyCode + " ";
            }
        }
    }

    internal enum BalanceTier
    {
        Critical,
        Low,
        Warning,
        Healthy
    }

    internal static class BalanceTierRules
    {
        public static BalanceTier Resolve(decimal balance)
        {
            if (balance <= 5m)
                return BalanceTier.Critical;
            if (balance <= 10m)
                return BalanceTier.Low;
            if (balance <= 50m)
                return BalanceTier.Warning;
            return BalanceTier.Healthy;
        }
    }

    internal sealed class BalanceApiException : Exception
    {
        public BalanceApiException(string message)
            : base(message)
        {
        }
    }

    internal static class DeepSeekBalanceApi
    {
        private const string BalanceEndpoint = "https://api.deepseek.com/user/balance";
        private static readonly HttpClient Client = CreateClient();

        public static async Task<BalanceSnapshot> FetchAsync(string apiKey)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new BalanceApiException("尚未设置 API 密钥。");

            using (var request = new HttpRequestMessage(HttpMethod.Get, BalanceEndpoint))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.TryAddWithoutValidation("User-Agent", "DeepSeekBalancePopup/1.0");

                HttpResponseMessage response;
                try
                {
                    response = await Client.SendAsync(request).ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                    throw new BalanceApiException("连接 DeepSeek 超时，请稍后重试。");
                }
                catch (HttpRequestException)
                {
                    throw new BalanceApiException("无法连接 DeepSeek，请检查网络。");
                }

                using (response)
                {
                    string content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                        throw BuildHttpError(response.StatusCode);

                    try
                    {
                        return ParseBalance(content);
                    }
                    catch (BalanceApiException)
                    {
                        throw;
                    }
                    catch
                    {
                        throw new BalanceApiException("DeepSeek 返回了无法识别的余额数据。");
                    }
                }
            }
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            return client;
        }

        private static BalanceApiException BuildHttpError(HttpStatusCode statusCode)
        {
            int code = (int)statusCode;
            if (code == 401)
                return new BalanceApiException("API 密钥无效、已过期或已被删除。");
            if (code == 403)
                return new BalanceApiException("当前密钥无权读取账户余额。");
            if (code == 429)
                return new BalanceApiException("请求过于频繁，请稍后再试。");
            if (code >= 500)
                return new BalanceApiException("DeepSeek 服务暂时不可用。");
            return new BalanceApiException("DeepSeek 返回错误（HTTP " + code + "）。");
        }

        private static BalanceSnapshot ParseBalance(string json)
        {
            var serializer = new JavaScriptSerializer();
            var root = serializer.DeserializeObject(json) as IDictionary<string, object>;
            if (root == null)
                throw new BalanceApiException("DeepSeek 返回了空数据。");

            object rawAvailable;
            bool isAvailable = root.TryGetValue("is_available", out rawAvailable)
                && Convert.ToBoolean(rawAvailable, CultureInfo.InvariantCulture);

            object rawInfos;
            if (!root.TryGetValue("balance_infos", out rawInfos))
                throw new BalanceApiException("DeepSeek 响应中没有余额信息。");

            var infos = rawInfos as IEnumerable<object>;
            if (infos == null)
                throw new BalanceApiException("DeepSeek 响应中的余额信息格式不正确。");

            var parsedInfos = new List<IDictionary<string, object>>();
            foreach (object item in infos)
            {
                var info = item as IDictionary<string, object>;
                if (info != null)
                    parsedInfos.Add(info);
            }

            if (parsedInfos.Count == 0)
                throw new BalanceApiException("该账户暂无余额信息。");

            var selected = parsedInfos.FirstOrDefault(
                info => string.Equals(ReadText(info, "currency"), "CNY", StringComparison.OrdinalIgnoreCase))
                ?? parsedInfos[0];

            return new BalanceSnapshot
            {
                CurrencyCode = ReadText(selected, "currency"),
                TotalBalance = ReadDecimal(selected, "total_balance"),
                GrantedBalance = ReadDecimal(selected, "granted_balance"),
                ToppedUpBalance = ReadDecimal(selected, "topped_up_balance"),
                IsAvailable = isAvailable,
                FetchedAt = DateTime.Now
            };
        }

        private static string ReadText(IDictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) && value != null
                ? Convert.ToString(value, CultureInfo.InvariantCulture)
                : string.Empty;
        }

        private static decimal ReadDecimal(IDictionary<string, object> values, string key)
        {
            string text = ReadText(values, key);
            decimal amount;
            if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
                return 0m;
            return amount;
        }
    }

    internal sealed class MainWindow : Window
    {
        private static readonly Brush Accent = Brush("#0E9F86");
        private static readonly Brush AccentSoft = Brush("#180E9F86");
        private static readonly Brush TextPrimary = Brush("#1C2430");
        private static readonly Brush TextSecondary = Brush("#5F6B7A");
        private static readonly Brush TextMuted = Brush("#8B95A3");
        private static readonly Brush ErrorColor = Brush("#CF4058");
        private static readonly Brush CriticalColor = Brush("#A31D34");
        private static readonly Brush WarningColor = Brush("#B66C00");
        private static readonly Brush SuccessColor = Brush("#0E9F86");
        private static readonly Brush YellowColor = Brush("#FFC400");
        private static readonly Brush OrangeColor = Brush("#D66A00");

        private readonly AppSettings _settings;
        private readonly DispatcherTimer _refreshTimer;
        private readonly TextBlock _balanceValue;
        private readonly System.Windows.Documents.Run _balanceAmountRun;
        private readonly System.Windows.Documents.Run _currencySuffixRun;
        private readonly TextBlock _grantedValue;
        private readonly TextBlock _toppedUpValue;
        private readonly TextBlock _statusText;
        private readonly TextBlock _lastUpdatedText;
        private readonly Border _statusPill;
        private readonly Ellipse _statusDot;
        private readonly Button _refreshButton;
        private UIElement _refreshIconVisual;
        private Button _topmostButton;
        private UIElement _topmostOutlineIcon;
        private UIElement _topmostFilledIcon;
        private Button _positionLockButton;
        private SettingsWindow _settingsWindow;
        private Forms.NotifyIcon _trayIcon;
        private Forms.ContextMenuStrip _trayMenu;
        private Drawing.Icon _trayIconImage;
        private bool _restoreSettingsAfterTray;

        private BalanceSnapshot _lastSnapshot;
        private bool _isLoading;
        private bool _isClosing;
        private readonly bool _startMinimized;

        public MainWindow(bool startMinimized)
        {
            _settings = AppSettings.Load();
            _startMinimized = startMinimized;

            Title = Program.AppTitle;
            Width = 372;
            Height = 270;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = !_startMinimized;
            if (_startMinimized)
                Opacity = 0;
            Topmost = _settings.AlwaysOnTop;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = AppTypography.FontFamily;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            var frame = new Border
            {
                Margin = new Thickness(14),
                CornerRadius = new CornerRadius(22),
                BorderThickness = new Thickness(1),
                BorderBrush = Brush("#D9E1E8"),
                Background = new LinearGradientBrush(
                    ColorFrom("#FFFFFF"),
                    ColorFrom("#F7FAFC"),
                    120),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 34,
                    ShadowDepth = 5,
                    Opacity = 0.18
                },
                Padding = new Thickness(22, 17, 22, 16)
            };
            Content = frame;

            var layout = new Grid();
            frame.Child = layout;

            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = BuildHeader();
            Grid.SetRow(header, 0);
            layout.Children.Add(header);

            var balanceBlock = new StackPanel();
            Grid.SetRow(balanceBlock, 2);
            layout.Children.Add(balanceBlock);

            var captionRow = new Grid();
            captionRow.ColumnDefinitions.Add(new ColumnDefinition());
            captionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            balanceBlock.Children.Add(captionRow);

            var balanceCaption = new TextBlock
            {
                Text = "账户可用余额",
                Foreground = TextSecondary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };

            var balanceHeading = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            balanceHeading.Children.Add(balanceCaption);

            _refreshButton = CreateIconButton("↻", "立即刷新");
            _refreshButton.Width = 28;
            _refreshButton.Height = 28;
            _refreshButton.Foreground = Accent;
            _refreshButton.Background = AccentSoft;
            _refreshButton.Margin = new Thickness(8, 0, 0, 0);
            _refreshIconVisual = CreateBootstrapRefreshIcon();
            _refreshButton.Content = _refreshIconVisual;
            System.Windows.Automation.AutomationProperties.SetName(_refreshButton, "立即刷新余额");
            _refreshButton.Click += delegate { RefreshBalanceAsync(); };
            balanceHeading.Children.Add(_refreshButton);
            captionRow.Children.Add(balanceHeading);

            _statusPill = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = Brush("#F1F5F8"),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_statusPill, 1);
            captionRow.Children.Add(_statusPill);

            var statusRow = new StackPanel { Orientation = Orientation.Horizontal };
            _statusPill.Child = statusRow;
            _statusDot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = TextMuted,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(_statusDot);
            _statusText = new TextBlock
            {
                Text = "等待设置",
                Foreground = TextSecondary,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(_statusText);

            _balanceValue = new TextBlock
            {
                FontSize = 38,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _balanceAmountRun = new System.Windows.Documents.Run("¥ --")
            {
                Foreground = Brushes.Black
            };
            _currencySuffixRun = new System.Windows.Documents.Run(string.Empty)
            {
                FontSize = 18,
                FontWeight = FontWeights.Normal,
                Foreground = TextMuted,
                BaselineAlignment = BaselineAlignment.Baseline
            };
            _balanceValue.Inlines.Add(_balanceAmountRun);
            _balanceValue.Inlines.Add(_currencySuffixRun);
            balanceBlock.Children.Add(_balanceValue);

            var detailsGrid = new Grid();
            detailsGrid.ColumnDefinitions.Add(new ColumnDefinition());
            detailsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            detailsGrid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(detailsGrid, 3);
            layout.Children.Add(detailsGrid);

            var grantedPanel = BuildDetailPanel("赠送余额", out _grantedValue);
            Grid.SetColumn(grantedPanel, 0);
            detailsGrid.Children.Add(grantedPanel);

            var toppedPanel = BuildDetailPanel("充值余额", out _toppedUpValue);
            Grid.SetColumn(toppedPanel, 2);
            detailsGrid.Children.Add(toppedPanel);

            var spacer = new Border();
            Grid.SetRow(spacer, 5);
            layout.Children.Add(spacer);

            _lastUpdatedText = new TextBlock
            {
                Text = "尚未更新",
                Foreground = TextMuted,
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
            Grid.SetRow(_lastUpdatedText, 6);
            layout.Children.Add(_lastUpdatedText);

            _refreshTimer = new DispatcherTimer(DispatcherPriority.Background);
            _refreshTimer.Tick += delegate { RefreshBalanceAsync(); };
            ApplyRefreshInterval();
            WindowDragHelper.Attach(this, delegate { return !_settings.PositionLocked; });

            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            KeyDown += MainWindow_KeyDown;
            InitializeTrayIcon();
        }

        private static Color ColorFrom(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private static Brush Brush(string hex)
        {
            return new SolidColorBrush(ColorFrom(hex));
        }

        private Grid BuildHeader()
        {
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var brand = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(brand);

            var mark = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 0, 9, 0)
            };
            mark.Child = CreateDeepSeekWhaleIcon();
            brand.Children.Add(mark);

            brand.Children.Add(
                new TextBlock
                {
                    Text = "DeepSeek balance",
                    Foreground = TextPrimary,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                });

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetColumn(actions, 1);
            header.Children.Add(actions);

            _positionLockButton = CreateIconButton("\uE72E", "固定窗口位置");
            _positionLockButton.FontFamily = new FontFamily("Segoe MDL2 Assets");
            _positionLockButton.FontSize = 13;
            System.Windows.Automation.AutomationProperties.SetName(_positionLockButton, "固定窗口位置");
            _positionLockButton.Click += delegate { TogglePositionLock(); };
            actions.Children.Add(_positionLockButton);
            UpdatePositionLockButton();

            _topmostButton = CreateIconButton(string.Empty, "窗口置顶");
            _topmostOutlineIcon = CreatePhosphorPushPinIcon(false);
            _topmostFilledIcon = CreatePhosphorPushPinIcon(true);
            System.Windows.Automation.AutomationProperties.SetName(_topmostButton, "窗口置顶");
            _topmostButton.Click += delegate { ToggleAlwaysOnTop(); };
            actions.Children.Add(_topmostButton);
            UpdateTopmostButton();

            var settingsButton = CreateIconButton("⚙", "设置");
            settingsButton.Click += delegate { ShowSettingsWindow(); };
            actions.Children.Add(settingsButton);

            var minimizeButton = CreateIconButton("\uE921", "最小化到系统托盘");
            minimizeButton.FontFamily = new FontFamily("Segoe MDL2 Assets");
            minimizeButton.FontSize = 12;
            System.Windows.Automation.AutomationProperties.SetName(minimizeButton, "隐藏到系统托盘");
            minimizeButton.Click += delegate { HideToTray(); };
            actions.Children.Add(minimizeButton);

            var closeButton = CreateIconButton("×", "关闭");
            closeButton.Width = 32;
            closeButton.Height = 32;
            closeButton.FontSize = 20;
            closeButton.Margin = new Thickness(4, -5, 0, 0);
            closeButton.Click += delegate { Close(); };
            actions.Children.Add(closeButton);

            return header;
        }

        private Border BuildDetailPanel(string caption, out TextBlock value)
        {
            var panel = new Border
            {
                Background = Brush("#F8FAFC"),
                BorderBrush = Brush("#E7EDF2"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(11, 7, 11, 8)
            };
            var stack = new StackPanel();
            panel.Child = stack;
            stack.Children.Add(
                new TextBlock
                {
                    Text = caption,
                    Foreground = TextMuted,
                    FontSize = 9.5
                });
            value = new TextBlock
            {
                Text = "—",
                Foreground = TextSecondary,
                FontSize = 13.5,
                FontWeight = FontWeights.Medium,
                Margin = new Thickness(0, 1, 0, 0)
            };
            stack.Children.Add(value);
            return panel;
        }

        private Button CreateIconButton(string text, string tooltip)
        {
            var button = new Button
            {
                Content = text,
                Width = 27,
                Height = 27,
                Margin = new Thickness(2, 0, 0, 0),
                Background = Brushes.Transparent,
                Foreground = TextSecondary,
                BorderThickness = new Thickness(0),
                FontSize = 16,
                FontFamily = new FontFamily("Segoe UI Symbol"),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Focusable = false
            };
            button.Style = CreateFlatButtonStyle();
            return button;
        }

        private static Viewbox CreateBootstrapRefreshIcon()
        {
            var canvas = new Canvas
            {
                Width = 16,
                Height = 16
            };
            canvas.Children.Add(
                new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(
                        "M 8 3 a 5 5 0 1 0 4.546 2.914 a 0.5 0.5 0 0 1 0.908 -0.417 A 6 6 0 1 1 8 2 Z"),
                    Fill = Accent
                });
            canvas.Children.Add(
                new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(
                        "M 8 4.466 V 0.534 a 0.25 0.25 0 0 1 0.41 -0.192 l 2.36 1.966 c 0.12 0.1 0.12 0.284 0 0.384 L 8.41 4.658 A 0.25 0.25 0 0 1 8 4.466 Z"),
                    Fill = Accent
                });
            return new Viewbox
            {
                Width = 18,
                Height = 18,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = canvas
            };
        }

        private static Viewbox CreatePhosphorPushPinIcon(bool filled)
        {
            const string outlineData =
                "M235.32 81.37 174.63 20.69a16 16 0 0 0-22.63 0L98.37 74.49c-10.66-3.34-35-7.37-60.4 13.14a16 16 0 0 0-1.29 23.78L85 159.71 42.34 202.34a8 8 0 0 0 11.32 11.32L96.29 171l48.29 48.29A16 16 0 0 0 155.9 224c.38 0 .75 0 1.13 0a15.93 15.93 0 0 0 11.64-6.33c19.64-26.1 17.75-47.32 13.19-60L235.33 104A16 16 0 0 0 235.32 81.37ZM224 92.69h0l-57.27 57.46a8 8 0 0 0-1.49 9.22c9.46 18.93-1.8 38.59-9.34 48.62L48 100.08c12.08-9.74 23.64-12.31 32.48-12.31A40.13 40.13 0 0 1 96.81 91a8 8 0 0 0 9.25-1.51L163.32 32 224 92.68Z";
            const string fillData =
                "M235.33 104 181.86 157.65c4.56 12.67 6.45 33.89-13.19 60A15.93 15.93 0 0 1 157 224c-.38 0-.75 0-1.13 0a16 16 0 0 1-11.32-4.69L96.29 171l-42.63 42.66a8 8 0 0 1-11.32-11.32L85 159.71 36.7 111.41A16 16 0 0 1 38 87.63c25.42-20.51 49.75-16.48 60.4-13.14L152 20.7a16 16 0 0 1 22.63 0l60.69 60.68A16 16 0 0 1 235.33 104Z";

            var canvas = new Canvas
            {
                Width = 256,
                Height = 256
            };

            if (!filled)
            {
                canvas.Children.Add(
                    new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse(fillData),
                        Fill = Brushes.White
                    });
            }

            canvas.Children.Add(
                new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(filled ? fillData : outlineData),
                    Fill = filled ? Brushes.Black : TextSecondary
                });

            return new Viewbox
            {
                Width = 15,
                Height = 15,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = canvas
            };
        }

        private static Viewbox CreateDeepSeekWhaleIcon()
        {
            const string whaleData =
                "M48.8354 10.0479C48.3232 9.79199 48.1025 10.2798 47.8032 10.5278C47.7007 10.6079 47.6143 10.7119 47.5273 10.8076C46.7793 11.624 45.9048 12.1597 44.7622 12.0957C43.0923 12 41.666 12.5356 40.4058 13.8398C40.1377 12.2319 39.2476 11.272 37.8926 10.6558C37.1836 10.3359 36.4668 10.0156 35.9702 9.31982C35.6235 8.82373 35.5293 8.27197 35.356 7.72754C35.2456 7.3999 35.1353 7.06396 34.7651 7.00781C34.3633 6.94385 34.2056 7.2876 34.0479 7.57568C33.418 8.75195 33.1733 10.0479 33.1973 11.3599C33.2524 14.312 34.4736 16.6641 36.8999 18.3359C37.1758 18.5278 37.2466 18.7197 37.1597 19C36.9946 19.5757 36.7974 20.1357 36.624 20.7119C36.5137 21.0801 36.3486 21.1597 35.9624 21C34.6309 20.4321 33.481 19.5918 32.4644 18.5757C30.7393 16.8721 29.1792 14.9917 27.2334 13.52C26.7764 13.1758 26.3193 12.856 25.8467 12.5518C23.8618 10.584 26.1069 8.96777 26.627 8.77588C27.1704 8.57568 26.8159 7.8877 25.0591 7.896C23.3022 7.90381 21.6953 8.50391 19.647 9.30371C19.3477 9.42383 19.0322 9.51172 18.7095 9.58398C16.8501 9.22363 14.9199 9.14355 12.9033 9.37598C9.10596 9.80762 6.07275 11.6396 3.84326 14.7681C1.16455 18.5278 0.53418 22.7998 1.30664 27.2559C2.11768 31.9521 4.46582 35.8398 8.07373 38.8799C11.8159 42.0322 16.1255 43.5762 21.041 43.2803C24.0269 43.104 27.3516 42.6963 31.1016 39.4561C32.0469 39.936 33.0396 40.1279 34.686 40.272C35.9546 40.3921 37.1758 40.208 38.1211 40.0078C39.6021 39.688 39.4995 38.2881 38.9639 38.0322C34.623 35.9678 35.5762 36.8081 34.71 36.1279C36.9155 33.4639 40.2402 30.6958 41.54 21.728C41.6426 21.0161 41.5557 20.5679 41.54 19.9917C41.5322 19.6396 41.6108 19.5039 42.0049 19.4639C43.0923 19.3359 44.1479 19.0317 45.1167 18.4878C47.9292 16.9199 49.064 14.3438 49.3315 11.2559C49.3711 10.7837 49.3237 10.2959 48.8354 10.0479ZM24.3262 37.8398C20.1196 34.4639 18.0791 33.3521 17.2358 33.3999C16.4482 33.4482 16.5898 34.3682 16.7632 34.9678C16.9443 35.5601 17.1812 35.9683 17.5117 36.4878C17.7402 36.832 17.8979 37.3442 17.2832 37.728C15.9282 38.584 13.5728 37.4399 13.4624 37.3838C10.7207 35.7358 8.42822 33.5601 6.81348 30.584C5.25342 27.7197 4.34766 24.6479 4.19775 21.3677C4.1582 20.5757 4.38672 20.2959 5.15869 20.1519C6.17529 19.96 7.22314 19.9199 8.23926 20.0718C12.5327 20.7119 16.1885 22.6719 19.2529 25.7759C21.002 27.5439 22.3252 29.6558 23.6885 31.7202C25.1377 33.9121 26.6978 36 28.6831 37.7119C29.3843 38.312 29.9434 38.7681 30.479 39.104C28.8643 39.2881 26.1699 39.3281 24.3262 37.8398ZM26.3433 24.6001C26.3433 24.248 26.6191 23.9678 26.9658 23.9678C27.0444 23.9678 27.1152 23.9839 27.1782 24.0078C27.2651 24.04 27.3438 24.0879 27.4067 24.1602C27.5171 24.272 27.5801 24.4321 27.5801 24.6001C27.5801 24.9521 27.3042 25.2319 26.9575 25.2319C26.6108 25.2319 26.3433 24.9521 26.3433 24.6001ZM32.6064 27.8799C32.2046 28.0479 31.8027 28.1919 31.4165 28.208C30.8179 28.2397 30.1641 27.9922 29.8096 27.688C29.2583 27.2158 28.8643 26.9521 28.6987 26.1279C28.6279 25.7759 28.6675 25.2319 28.7305 24.9199C28.8721 24.248 28.7144 23.8159 28.2495 23.4238C27.8716 23.104 27.3911 23.0161 26.8633 23.0161C26.666 23.0161 26.4849 22.9277 26.3511 22.856C26.1304 22.7441 25.9492 22.4639 26.1226 22.1201C26.1777 22.0078 26.4458 21.7358 26.5088 21.688C27.2256 21.272 28.0527 21.4077 28.8169 21.7197C29.5259 22.0161 30.0615 22.5601 30.834 23.3281C31.6216 24.2559 31.7632 24.5117 32.2124 25.208C32.5669 25.752 32.8901 26.312 33.1104 26.9521C33.2446 27.3521 33.0713 27.6802 32.6064 27.8799Z";

            var canvas = new Canvas
            {
                Width = 50,
                Height = 50
            };
            canvas.Children.Add(
                new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(whaleData),
                    Fill = Brush("#4D6BFE")
                });

            return new Viewbox
            {
                Width = 24,
                Height = 24,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = canvas
            };
        }

        private static Style CreateFlatButtonStyle()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            template.VisualTree = border;

            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.68));
            style.Triggers.Add(hover);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.42));
            style.Triggers.Add(pressed);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.35));
            style.Triggers.Add(disabled);
            return style;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            PositionWindow();
            _refreshTimer.Start();

            if (_settings.HasApiKey)
            {
                RefreshBalanceAsync();
            }
            else
            {
                SetStatus("需要设置密钥", WarningColor, "请先设置 DeepSeek API 密钥。");
                _lastUpdatedText.Text = "尚未配置 API";
                if (!_startMinimized)
                {
                    Dispatcher.BeginInvoke(
                        new Action(ShowSettingsWindow),
                        DispatcherPriority.ApplicationIdle);
                }
            }

            if (_startMinimized)
            {
                Dispatcher.BeginInvoke(
                    new Action(delegate
                    {
                        HideToTray();
                        Opacity = 1;
                    }),
                    DispatcherPriority.ApplicationIdle);
            }
        }

        private void PositionWindow()
        {
            Rect area = SystemParameters.WorkArea;
            bool hasSavedPosition =
                !double.IsNaN(_settings.WindowLeft)
                && !double.IsNaN(_settings.WindowTop)
                && _settings.WindowLeft < area.Right - 80
                && _settings.WindowTop < area.Bottom - 80
                && _settings.WindowLeft + 80 > area.Left
                && _settings.WindowTop + 80 > area.Top;

            if (hasSavedPosition)
            {
                Left = _settings.WindowLeft;
                Top = _settings.WindowTop;
            }
            else
            {
                Left = Math.Max(area.Left + 18, area.Right - Width - 24);
                Top = area.Top + 24;
            }
        }

        private void MainWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5 || (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.Control))
            {
                e.Handled = true;
                RefreshBalanceAsync();
            }
        }

        private async void RefreshBalanceAsync()
        {
            if (_isLoading || _isClosing)
                return;

            if (!_settings.HasApiKey)
            {
                SetStatus("需要设置密钥", WarningColor, "请先设置 DeepSeek API 密钥。");
                ShowSettingsWindow();
                return;
            }

            _isLoading = true;
            _refreshButton.IsEnabled = false;
            _refreshButton.Content = new TextBlock
            {
                Text = "…",
                Foreground = Accent,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (_lastSnapshot == null)
                SetStatus("正在连接", Accent, "正在从 DeepSeek 获取余额。");

            try
            {
                BalanceSnapshot snapshot = await DeepSeekBalanceApi.FetchAsync(_settings.GetApiKey());
                if (_isClosing)
                    return;

                _lastSnapshot = snapshot;
                RenderSnapshot(snapshot);
            }
            catch (Exception ex)
            {
                if (_isClosing)
                    return;

                string message = ex is BalanceApiException
                    ? ex.Message
                    : "刷新余额失败，请稍后重试。";
                RenderRefreshError(message);
            }
            finally
            {
                _isLoading = false;
                _refreshButton.IsEnabled = true;
                _refreshButton.Content = _refreshIconVisual;
            }
        }

        private void RenderSnapshot(BalanceSnapshot snapshot)
        {
            string symbol = snapshot.CurrencySymbol;
            _balanceAmountRun.Text = symbol + FormatMoney(snapshot.TotalBalance);
            _currencySuffixRun.Text = "\u200A" + snapshot.CurrencyCode;
            _balanceAmountRun.Foreground = Brushes.Black;
            _grantedValue.Text = symbol + FormatMoney(snapshot.GrantedBalance);
            _toppedUpValue.Text = symbol + FormatMoney(snapshot.ToppedUpBalance);
            _lastUpdatedText.Text = "最后更新 " + snapshot.FetchedAt.ToString("HH:mm:ss");
            if (_trayIcon != null)
                _trayIcon.Text = "DeepSeek balance " + _balanceAmountRun.Text;

            if (!snapshot.IsAvailable)
            {
                SetStatus("账户不可用", ErrorColor, "DeepSeek 标记当前账户余额不可用。");
            }
            else if (BalanceTierRules.Resolve(snapshot.TotalBalance) == BalanceTier.Critical)
            {
                SetStatus(
                    "余额告急",
                    CriticalColor,
                    "当前余额不高于 " + symbol + "5.00，状态为深红色。");
            }
            else if (BalanceTierRules.Resolve(snapshot.TotalBalance) == BalanceTier.Low)
            {
                SetStatus(
                    "余额偏低",
                    OrangeColor,
                    "当前余额在 " + symbol + "5.01 到 " + symbol + "10.00 之间，状态为橙色。");
            }
            else if (BalanceTierRules.Resolve(snapshot.TotalBalance) == BalanceTier.Warning)
            {
                SetStatus(
                    "余额提醒",
                    YellowColor,
                    "当前余额在 " + symbol + "10.01 到 " + symbol + "50.00 之间，状态为黄色。");
            }
            else
            {
                SetStatus(
                    "余额充足",
                    SuccessColor,
                    "当前余额高于 " + symbol + "50.00，状态为绿色。");
            }
        }

        private void RenderRefreshError(string message)
        {
            if (_lastSnapshot == null)
            {
                _balanceAmountRun.Text = "¥ --";
                _currencySuffixRun.Text = string.Empty;
                _grantedValue.Text = "—";
                _toppedUpValue.Text = "—";
                _lastUpdatedText.Text = "读取失败";
            }
            else
            {
                _lastUpdatedText.Text = "最后成功 " + _lastSnapshot.FetchedAt.ToString("HH:mm:ss");
            }

            _balanceAmountRun.Foreground = Brushes.Black;
            SetStatus("刷新失败", ErrorColor, message);
        }

        private void SetStatus(string text, Brush color, string tooltip)
        {
            _statusText.Text = text;
            _statusText.Foreground = color;
            _statusDot.Fill = color;
            _statusPill.ToolTip = tooltip;
            _statusPill.ToolTip = tooltip;
        }

        private void ShowSettingsWindow()
        {
            if (_isClosing)
                return;

            if (_settingsWindow != null)
            {
                if (_settingsWindow.WindowState == WindowState.Minimized)
                    _settingsWindow.WindowState = WindowState.Normal;
                _settingsWindow.Activate();
                return;
            }

            var settingsWindow = new SettingsWindow(_settings)
            {
                Owner = this
            };
            _settingsWindow = settingsWindow;

            settingsWindow.SettingsSaved += delegate
            {
                try
                {
                    _settings.Save();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "设置已通过验证，但无法写入本机：\n" + ex.Message,
                        Program.AppTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                ApplyRefreshInterval();
                RefreshBalanceAsync();
            };
            settingsWindow.Closed += delegate { _settingsWindow = null; };
            settingsWindow.Show();
        }

        private void InitializeTrayIcon()
        {
            try
            {
                _trayIconImage = Drawing.Icon.ExtractAssociatedIcon(
                    Process.GetCurrentProcess().MainModule.FileName);
            }
            catch
            {
                // The default Windows icon is used below.
            }

            if (_trayIconImage == null)
                _trayIconImage = (Drawing.Icon)Drawing.SystemIcons.Application.Clone();

            _trayMenu = new Forms.ContextMenuStrip
            {
                BackColor = Drawing.Color.White,
                ShowImageMargin = false,
                Font = new Drawing.Font("Microsoft YaHei UI", 9f)
            };

            var showItem = new Forms.ToolStripMenuItem("显示余额窗口");
            showItem.Click += delegate { RestoreFromTray(); };
            _trayMenu.Items.Add(showItem);

            var refreshItem = new Forms.ToolStripMenuItem("立即刷新余额");
            refreshItem.Click += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { RefreshBalanceAsync(); }));
            };
            _trayMenu.Items.Add(refreshItem);

            var settingsItem = new Forms.ToolStripMenuItem("打开设置");
            settingsItem.Click += delegate
            {
                RestoreFromTray();
                ShowSettingsWindow();
            };
            _trayMenu.Items.Add(settingsItem);

            var hideItem = new Forms.ToolStripMenuItem("隐藏到系统托盘");
            hideItem.Click += delegate { HideToTray(); };
            _trayMenu.Items.Add(hideItem);
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());

            var exitItem = new Forms.ToolStripMenuItem("退出 DeepSeek balance");
            exitItem.Click += delegate { Close(); };
            _trayMenu.Items.Add(exitItem);

            _trayIcon = new Forms.NotifyIcon
            {
                Icon = _trayIconImage,
                Text = "DeepSeek balance",
                Visible = true,
                ContextMenuStrip = _trayMenu
            };
            _trayIcon.DoubleClick += delegate
            {
                Dispatcher.BeginInvoke(new Action(RestoreFromTray));
            };
        }

        private void HideToTray()
        {
            if (_isClosing)
                return;

            _restoreSettingsAfterTray = _settingsWindow != null && _settingsWindow.IsVisible;
            if (_restoreSettingsAfterTray)
                _settingsWindow.Hide();

            ShowInTaskbar = false;
            Hide();
        }

        private void RestoreFromTray()
        {
            if (_isClosing)
                return;

            ShowInTaskbar = true;
            Opacity = 1;
            if (!IsVisible)
                Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();

            if (_restoreSettingsAfterTray && _settingsWindow != null)
            {
                _settingsWindow.Show();
                _settingsWindow.Activate();
            }
            _restoreSettingsAfterTray = false;
        }

        private void ApplyRefreshInterval()
        {
            _refreshTimer.Interval = TimeSpan.FromSeconds(
                Math.Max(30, Math.Min(3600, _settings.RefreshSeconds)));
        }

        private void ToggleAlwaysOnTop()
        {
            _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
            Topmost = _settings.AlwaysOnTop;
            UpdateTopmostButton();
            try
            {
                _settings.Save();
            }
            catch
            {
                // The toggle still applies for the current session.
            }
        }

        private void TogglePositionLock()
        {
            _settings.PositionLocked = !_settings.PositionLocked;
            UpdatePositionLockButton();
            try
            {
                _settings.Save();
            }
            catch
            {
                // The lock still applies for the current session.
            }
        }

        private void UpdatePositionLockButton()
        {
            _positionLockButton.Foreground = _settings.PositionLocked ? Accent : TextMuted;
            _positionLockButton.Background = _settings.PositionLocked ? AccentSoft : Brushes.Transparent;
            _positionLockButton.ToolTip = _settings.PositionLocked
                ? "位置已锁定，点击解锁"
                : "固定当前位置，锁定后无法拖动";
        }

        private void UpdateTopmostButton()
        {
            _topmostButton.Content = _settings.AlwaysOnTop
                ? _topmostFilledIcon
                : _topmostOutlineIcon;
            _topmostButton.ToolTip = _settings.AlwaysOnTop
                ? "窗口置顶已开启，点击取消置顶"
                : "窗口已取消置顶，点击开启";
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _isClosing = true;
            _refreshTimer.Stop();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_trayMenu != null)
            {
                _trayMenu.Dispose();
                _trayMenu = null;
            }
            if (_trayIconImage != null)
            {
                _trayIconImage.Dispose();
                _trayIconImage = null;
            }
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
            try
            {
                _settings.Save();
            }
            catch
            {
                // Closing should not be blocked by a settings write failure.
            }
        }

        private static string FormatMoney(decimal value)
        {
            return value.ToString("#,##0.00", CultureInfo.InvariantCulture);
        }
    }

    internal sealed class SettingsWindow : Window
    {
        private static readonly Brush Accent = Brush("#0E9F86");
        private static readonly Brush AccentSoft = Brush("#180E9F86");
        private static readonly Brush TextPrimary = Brush("#1C2430");
        private static readonly Brush TextSecondary = Brush("#5F6B7A");
        private static readonly Brush TextMuted = Brush("#8B95A3");
        private static readonly Brush ErrorColor = Brush("#CF4058");

        private readonly AppSettings _settings;
        private readonly PasswordBox _apiKeyBox;
        private readonly TextBox _intervalBox;
        private readonly ToggleButton _startupToggle;
        private readonly TextBlock _feedbackText;
        private readonly Button _saveAndTestButton;
        private readonly Button _saveOnlyButton;
        private bool _isSaving;
        private bool _updatingStartupToggle;

        public event EventHandler SettingsSaved;

        public SettingsWindow(AppSettings settings)
        {
            _settings = settings;

            Title = "DeepSeek balance 设置";
            Width = 446;
            Height = 421;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = AppTypography.FontFamily;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            var frame = new Border
            {
                Margin = new Thickness(14),
                CornerRadius = new CornerRadius(22),
                BorderThickness = new Thickness(1),
                BorderBrush = Brush("#D9E1E8"),
                Background = new LinearGradientBrush(
                    ColorFrom("#FFFFFF"),
                    ColorFrom("#F7FAFC"),
                    120),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 34,
                    ShadowDepth = 5,
                    Opacity = 0.2
                },
                Padding = new Thickness(25, 19, 25, 21)
            };
            Content = frame;

            var layout = new Grid();
            frame.Child = layout;
            for (int i = 0; i < 10; i++)
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new Grid();
            layout.Children.Add(header);
            Grid.SetRow(header, 0);

            var titleStack = new StackPanel();
            header.Children.Add(titleStack);
            titleStack.Children.Add(
                new TextBlock
                {
                    Text = "账户连接",
                    Foreground = TextPrimary,
                    FontSize = 18,
                    FontWeight = FontWeights.SemiBold
                });
            titleStack.Children.Add(
                new TextBlock
                {
                    Text = "余额只从 DeepSeek 官方接口读取",
                    Foreground = TextMuted,
                    FontSize = 10.5,
                    Margin = new Thickness(0, 3, 0, 0)
                });

            var closeButton = CreateCloseButton();
            closeButton.HorizontalAlignment = HorizontalAlignment.Right;
            closeButton.VerticalAlignment = VerticalAlignment.Top;
            closeButton.Click += delegate { Close(); };
            header.Children.Add(closeButton);

            AddGap(layout, 1, 19);

            var keyLabelRow = new Grid();
            Grid.SetRow(keyLabelRow, 2);
            layout.Children.Add(keyLabelRow);
            keyLabelRow.Children.Add(
                new TextBlock
                {
                    Text = "API 密钥",
                    Foreground = TextSecondary,
                    FontSize = 11
                });

            var link = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                FontSize = 10.5
            };
            var hyperlink = new System.Windows.Documents.Hyperlink(
                new System.Windows.Documents.Run("打开 DeepSeek 密钥页面 ↗"))
            {
                Foreground = Accent,
                TextDecorations = null,
                Cursor = Cursors.Hand
            };
            hyperlink.Click += delegate { OpenUrl("https://platform.deepseek.com/api_keys"); };
            link.Inlines.Add(hyperlink);
            keyLabelRow.Children.Add(link);

            _apiKeyBox = new PasswordBox
            {
                Height = 39,
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(11, 7, 11, 7),
                Background = Brush("#F7F9FB"),
                Foreground = TextPrimary,
                BorderBrush = Brush("#D7E0E8"),
                BorderThickness = new Thickness(1),
                CaretBrush = Accent,
                FontFamily = AppTypography.FontFamily,
                FontSize = 12,
                PasswordChar = '●'
            };
            Grid.SetRow(_apiKeyBox, 3);
            layout.Children.Add(_apiKeyBox);

            var keyHint = new TextBlock
            {
                Text = _settings.HasApiKey
                    ? "已保存一个密钥；留空将保持不变。密钥使用 Windows 用户级加密保存。"
                    : "粘贴以 sk- 开头的 API 密钥。密钥使用 Windows 用户级加密保存。",
                Foreground = TextMuted,
                FontSize = 9.5,
                Margin = new Thickness(1, 5, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(keyHint, 4);
            layout.Children.Add(keyHint);

            AddGap(layout, 5, 16);

            var options = new Grid();
            options.ColumnDefinitions.Add(new ColumnDefinition());
            options.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            options.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(options, 6);
            layout.Children.Add(options);

            var intervalStack = BuildOptionStack("刷新间隔（秒）");
            _intervalBox = CreateTextBox(_settings.RefreshSeconds.ToString(CultureInfo.InvariantCulture));
            _intervalBox.ToolTip = "可设置为 30 到 3600 秒。";
            intervalStack.Children.Add(_intervalBox);
            options.Children.Add(intervalStack);

            var startupStack = BuildOptionStack("开机自启动");
            var startupRow = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            startupRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            startupRow.ColumnDefinitions.Add(new ColumnDefinition());

            bool startupEnabled = StartupRegistration.IsEnabled();
            _startupToggle = new ToggleButton
            {
                Width = 42,
                Height = 24,
                IsChecked = startupEnabled,
                Style = CreateSwitchStyle(),
                Cursor = Cursors.Hand,
                Focusable = true,
                ToolTip = startupEnabled ? "已开启，登录 Windows 后在系统托盘运行" : "已关闭"
            };
            System.Windows.Automation.AutomationProperties.SetName(_startupToggle, "开机自启动");
            _startupToggle.Checked += delegate
            {
                if (!_updatingStartupToggle)
                    ToggleStartupRegistration();
            };
            _startupToggle.Unchecked += delegate
            {
                if (!_updatingStartupToggle)
                    ToggleStartupRegistration();
            };
            startupRow.Children.Add(_startupToggle);

            var startupHint = new TextBlock
            {
                Text = "登录后在系统托盘运行",
                Foreground = TextMuted,
                FontSize = 9.5,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetColumn(startupHint, 1);
            startupRow.Children.Add(startupHint);
            startupStack.Children.Add(startupRow);
            Grid.SetColumn(startupStack, 2);
            options.Children.Add(startupStack);

            AddGap(layout, 7, 14);

            _feedbackText = new TextBlock
            {
                Text = "建议保持 60 秒刷新，减少不必要的请求。",
                Foreground = TextMuted,
                FontSize = 10,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 30
            };
            Grid.SetRow(_feedbackText, 8);
            layout.Children.Add(_feedbackText);

            var actionRow = new Grid();
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition());
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(actionRow, 10);
            layout.Children.Add(actionRow);

            _saveOnlyButton = CreateFooterButton("仅保存", false);
            _saveOnlyButton.Click += delegate { SaveSettingsAsync(false); };
            actionRow.Children.Add(_saveOnlyButton);

            _saveAndTestButton = CreateFooterButton("测试并保存", true);
            _saveAndTestButton.Click += delegate { SaveSettingsAsync(true); };
            Grid.SetColumn(_saveAndTestButton, 4);
            actionRow.Children.Add(_saveAndTestButton);

            WindowDragHelper.Attach(this);
        }

        private static void AddGap(Grid layout, int row, double height)
        {
            var gap = new Border { Height = height };
            Grid.SetRow(gap, row);
            layout.Children.Add(gap);
        }

        private static StackPanel BuildOptionStack(string label)
        {
            var stack = new StackPanel();
            stack.Children.Add(
                new TextBlock
                {
                    Text = label,
                    Foreground = TextSecondary,
                    FontSize = 11
                });
            return stack;
        }

        private static Style CreateSwitchStyle()
        {
            var template = new ControlTemplate(typeof(ToggleButton));
            var track = new FrameworkElementFactory(typeof(Border), "track");
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            track.SetValue(Border.BackgroundProperty, Brush("#D7DEE5"));

            var thumb = new FrameworkElementFactory(typeof(Ellipse), "thumb");
            thumb.SetValue(FrameworkElement.WidthProperty, 18d);
            thumb.SetValue(FrameworkElement.HeightProperty, 18d);
            thumb.SetValue(Shape.FillProperty, Brushes.White);
            thumb.SetValue(FrameworkElement.MarginProperty, new Thickness(3));
            thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            thumb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            track.AppendChild(thumb);
            template.VisualTree = track;

            var style = new Style(typeof(ToggleButton));
            style.Setters.Add(new Setter(Control.TemplateProperty, template));

            var checkedTrigger = new Trigger
            {
                Property = ToggleButton.IsCheckedProperty,
                Value = true
            };
            var checkedBackground = new Setter(Border.BackgroundProperty, Accent)
            {
                TargetName = "track"
            };
            var checkedThumb = new Setter(
                FrameworkElement.HorizontalAlignmentProperty,
                HorizontalAlignment.Right)
            {
                TargetName = "thumb"
            };
            checkedTrigger.Setters.Add(checkedBackground);
            checkedTrigger.Setters.Add(checkedThumb);
            template.Triggers.Add(checkedTrigger);

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.82));
            style.Triggers.Add(hover);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4));
            style.Triggers.Add(disabled);
            return style;
        }

        private void ToggleStartupRegistration()
        {
            bool enabled = _startupToggle.IsChecked == true;
            try
            {
                StartupRegistration.SetEnabled(enabled);
                _startupToggle.ToolTip = enabled
                    ? "已开启，登录 Windows 后在系统托盘运行"
                    : "已关闭";
                ShowFeedback(
                    enabled ? "已开启开机自启动，登录后将在系统托盘运行。" : "已关闭开机自启动。",
                    false);
            }
            catch
            {
                _updatingStartupToggle = true;
                _startupToggle.IsChecked = !enabled;
                _updatingStartupToggle = false;
                ShowFeedback("无法修改开机自启动设置，请检查当前用户的系统权限。", true);
            }
        }

        private static TextBox CreateTextBox(string text)
        {
            return new TextBox
            {
                Text = text,
                Height = 37,
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(10, 6, 10, 6),
                Background = Brush("#F7F9FB"),
                Foreground = TextPrimary,
                BorderBrush = Brush("#D7E0E8"),
                BorderThickness = new Thickness(1),
                CaretBrush = Accent,
                FontFamily = AppTypography.FontFamily,
                FontSize = 12
            };
        }

        private static Button CreateFooterButton(string text, bool primary)
        {
            var button = new Button
            {
                Content = text,
                Height = 34,
                MinWidth = primary ? 100 : 64,
                Padding = new Thickness(14, 0, 14, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                Focusable = false,
                Background = primary ? Accent : Brush("#FFFFFF"),
                Foreground = primary ? Brushes.White : TextSecondary,
                BorderBrush = primary ? Accent : Brush("#D9E1E8"),
                BorderThickness = new Thickness(1)
            };
            button.Style = CreateButtonStyle();
            return button;
        }

        private Button CreateCloseButton()
        {
            var button = new Button
            {
                Content = "×",
                Width = 28,
                Height = 28,
                Background = Brushes.Transparent,
                Foreground = TextSecondary,
                BorderThickness = new Thickness(0),
                FontSize = 16,
                FontFamily = new FontFamily("Segoe UI Symbol"),
                Cursor = Cursors.Hand,
                Focusable = false
            };
            button.Style = CreateButtonStyle();
            return button;
        }

        private static Style CreateButtonStyle()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            template.VisualTree = border;

            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.76));
            style.Triggers.Add(hover);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5));
            style.Triggers.Add(pressed);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.35));
            style.Triggers.Add(disabled);
            return style;
        }

        private async void SaveSettingsAsync(bool testConnection)
        {
            if (_isSaving)
                return;

            string enteredKey = _apiKeyBox.Password.Trim();
            string apiKey = string.IsNullOrWhiteSpace(enteredKey)
                ? _settings.GetApiKey()
                : enteredKey;

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                ShowFeedback("请先填写 DeepSeek API 密钥。", true);
                _apiKeyBox.Focus();
                return;
            }

            int seconds;
            if (!int.TryParse(_intervalBox.Text.Trim(), out seconds) || seconds < 30 || seconds > 3600)
            {
                ShowFeedback("刷新间隔请输入 30 到 3600 之间的整数。", true);
                _intervalBox.Focus();
                return;
            }

            SetBusy(true, testConnection ? "正在向 DeepSeek 验证密钥…" : "正在保存…");

            try
            {
                if (testConnection)
                {
                    BalanceSnapshot snapshot = await DeepSeekBalanceApi.FetchAsync(apiKey);
                    ShowFeedback(
                        "连接成功。当前余额 "
                        + snapshot.CurrencySymbol
                        + snapshot.TotalBalance.ToString("#,##0.00", CultureInfo.InvariantCulture)
                        + "。",
                        false);
                }

                _settings.SetApiKey(apiKey);
                _settings.RefreshSeconds = seconds;
                EventHandler handler = SettingsSaved;
                if (handler != null)
                    handler(this, EventArgs.Empty);
                Close();
            }
            catch (BalanceApiException ex)
            {
                ShowFeedback(ex.Message, true);
                SetBusy(false, null);
            }
            catch (CryptographicException)
            {
                ShowFeedback("无法加密密钥，请确认当前 Windows 用户配置正常。", true);
                SetBusy(false, null);
            }
            catch (Exception)
            {
                ShowFeedback("保存时遇到错误，请稍后重试。", true);
                SetBusy(false, null);
            }
        }

        private void SetBusy(bool busy, string message)
        {
            _isSaving = busy;
            _saveAndTestButton.IsEnabled = !busy;
            _saveOnlyButton.IsEnabled = !busy;
            _apiKeyBox.IsEnabled = !busy;
            _intervalBox.IsEnabled = !busy;
            if (message != null)
                ShowFeedback(message, false);
        }

        private void ShowFeedback(string message, bool isError)
        {
            _feedbackText.Text = message;
            _feedbackText.Foreground = isError ? ErrorColor : TextSecondary;
        }

        private static Color ColorFrom(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private static Brush Brush(string hex)
        {
            return new SolidColorBrush(ColorFrom(hex));
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch
            {
                // The link is optional; a browser failure should not disrupt settings.
            }
        }
    }
}
