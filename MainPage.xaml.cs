using CommunityToolkit.Maui.Core;
using System.Security.Cryptography;
using System.Text.Json;
using Mosy_proekt_2.Services;

namespace Mosy_proekt_2
{
    public partial class MainPage : ContentPage
    {
        private const string TaskStorageKey = "task-manager-data-v1";
        private const string AccountStorageKey = "mosy-accounts-v1";
        private const string SessionStorageKey = "mosy-session-v1";
        private const string InviteStorageKey = "mosy-invite-v1";
        private const string InviteExpiryKey = "mosy-invite-expiry-v1";
        private const int PasswordIterations = 150_000;
        private static readonly string[] AllowedExtensions = ["Barcha fayllar", ".xlsx", ".jpg", ".jpeg", ".png", ".rar", ".pdf", ".docx", ".mp4"];
        private const int PreDeadlineReminderMinutes = 10;
        private const int OverdueReminderMinutes = 15;
        private const string ReminderModeKeyPrefix = "mosy-reminder-mode:";
        private const string ReminderToneKeyPrefix = "mosy-reminder-tone:";
        private const string ThemeStorageKey = "mosy-background-theme-v1";
        private static readonly string[] ReminderModes = ["Madina ovozi", "Faqat vibratsiya", "Madina + vibratsiya", "Ogohlantirish ohangi", "Ohang + vibratsiya"];
        private static readonly string[] ReminderTones = ["Yumshoq", "Ikki martalik", "Kuchli"];
        private static readonly string[] PhoneCountries = ["🇺🇿 O'zbekiston +998", "🇰🇿 Qozog'iston +7", "🇷🇺 Rossiya +7", "🇰🇬 Qirg'iziston +996", "🇹🇯 Tojikiston +992", "🇦🇿 Ozarbayjon +994", "🇹🇷 Turkiya +90", "🇦🇪 BAA +971", "🇸🇦 Saudiya Arabistoni +966", "🇬🇧 Buyuk Britaniya +44", "🇺🇸 AQSh +1", "🇩🇪 Germaniya +49", "🇫🇷 Fransiya +33", "🇮🇹 Italiya +39", "🇪🇸 Ispaniya +34", "🇯🇵 Yaponiya +81", "🇰🇷 Janubiy Koreya +82", "🇨🇳 Xitoy +86", "🇮🇳 Hindiston +91", "🇵🇰 Pokiston +92", "🇺🇦 Ukraina +380"];
        private readonly List<WorkTask> _tasks;
        private readonly List<UserAccount> _accounts;
        private readonly SemaphoreSlim _reminderPlaybackLock = new(1, 1);
        private readonly List<(string Name, CheckBox CheckBox)> _assigneeChecks = [];
        private readonly MosyApiClient _api = new();
        private UserAccount? _currentUser;
        private bool _restoringSession;
        private bool _refreshingCloudData;
        private string? _excelTemplatePath;
        private string? _excelTemplateName;
        private bool _reminderTimerStarted;
        private bool _reminderCheckRunning;
        private bool _showRegistration;
        private bool _registrationAsEmployee = true;
        private bool _introCompleted;
        private CancellationTokenSource? _authErrorDismissal;
        private string _employeeSection = "Calendar";

        public MainPage()
        {
            InitializeComponent();
            ApplyBackgroundTheme(Preferences.Get(ThemeStorageKey, "Tungi"));
            _tasks = LoadTasks();
            _accounts = LoadAccounts();
            _registrationAsEmployee = _accounts.Count > 0;
            _showRegistration = _accounts.Count == 0;
            ExtensionPicker.ItemsSource = AllowedExtensions;
            ExtensionPicker.SelectedIndex = 0;
            ReminderModePicker.ItemsSource = ReminderModes;
            ReminderModePicker.SelectedIndex = 0;
            ReminderTonePicker.ItemsSource = ReminderTones;
            ReminderTonePicker.SelectedIndex = 1;
            LoginCountryPicker.ItemsSource = PhoneCountries;
            RegisterCountryPicker.ItemsSource = PhoneCountries;
            LoginCountryPicker.SelectedIndex = 0;
            RegisterCountryPicker.SelectedIndex = 0;
            DueDatePicker.Date = DateTime.Today;
            DueTimePicker.Time = DateTime.Now.AddHours(1).TimeOfDay;
            BuildAssigneeChoices();

            _currentUser = null;
            ShowScreen();
        }

        private async void OnCheckUpdateClicked(object? sender, EventArgs e)
        {
#if ANDROID
            UpdateButton.IsEnabled = false;
            try
            {
                var update = await AppUpdateService.CheckAsync();
                if (update is null)
                {
                    await DisplayAlertAsync("Yangilanish", "Server yangi versiyani e'lon qilmagan yoki sizda oxirgi e'lon qilingan versiya o'rnatilgan.", "Yopish");
                    return;
                }
                if (!await DisplayAlertAsync("Yangi versiya", $"{update.VersionName} versiyasini yuklab olib o'rnatishni xohlaysizmi?", "Yuklab olish", "Bekor qilish"))
                    return;
                var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("Android oynasi mavjud emas.");
                if (activity.PackageManager?.CanRequestPackageInstalls() != true)
                {
                    await DisplayAlertAsync("O'rnatishga ruxsat", "Keyingi oynada ushbu ilovadan o'rnatishga ruxsat bering, so'ng Yangilanish tugmasini qayta bosing.", "Davom etish");
                    var settings = new Android.Content.Intent(Android.Provider.Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse($"package:{activity.PackageName}"));
                    activity.StartActivity(settings);
                    return;
                }
                UpdateButton.Text = "Yuklanmoqda...";
                var path = await AppUpdateService.DownloadAsync(update);
                var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(activity, $"{activity.PackageName}.fileProvider", new Java.IO.File(path));
                var intent = new Android.Content.Intent(Android.Content.Intent.ActionView);
                intent.SetDataAndType(uri, "application/vnd.android.package-archive");
                intent.AddFlags(Android.Content.ActivityFlags.GrantReadUriPermission);
                activity.StartActivity(intent);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or UnauthorizedAccessException or Android.Content.ActivityNotFoundException or Java.Lang.SecurityException)
            {
                await DisplayAlertAsync("Yangilash amalga oshmadi", $"Internet va yangilanish sozlamalarini tekshiring: {exception.Message}", "Yopish");
            }
            finally
            {
                UpdateButton.IsEnabled = true;
                UpdateButton.Text = "Yangilanish";
            }
#else
            await DisplayAlertAsync("Yangilanish", "APK yangilash faqat Android qurilmalari uchun.", "Yopish");
#endif
        }

        private async void OnChooseThemeClicked(object? sender, EventArgs e)
        {
            var theme = await DisplayActionSheetAsync("Fon mavzusini tanlang", "Bekor qilish", null, "Tungi", "Kunduzgi", "Okean", "Binafsha");
            if (theme is not ("Tungi" or "Kunduzgi" or "Okean" or "Binafsha"))
                return;

            Preferences.Set(ThemeStorageKey, theme);
            ApplyBackgroundTheme(theme);
        }

        private void ApplyBackgroundTheme(string theme)
        {
            var (background, glowTop, glowSide, heading, brand) = theme switch
            {
                "Kunduzgi" => ("#E7F2F4", "#5537D6A0", "#554C9CE8", "#14213D", "#087E8B"),
                "Okean" => ("#073C50", "#6650E3C2", "#554F8EFF", "#FFFFFF", "#81F2E0"),
                "Binafsha" => ("#261A43", "#66A67BFF", "#55EA79BD", "#FFFFFF", "#DFC9FF"),
                _ => ("#10172A", "#5537D6A0", "#553A7BFF", "#FFFFFF", "#50D8C1")
            };
            PageBackground.BackgroundColor = Color.FromArgb(background);
            ThemeGlowTop.Fill = new SolidColorBrush(Color.FromArgb(glowTop));
            ThemeGlowSide.Fill = new SolidColorBrush(Color.FromArgb(glowSide));
            PageHeadingLabel.TextColor = Color.FromArgb(heading);
            BrandLabel.TextColor = Color.FromArgb(brand);
            ReminderInfoLabel.TextColor = Color.FromArgb(theme == "Kunduzgi" ? "#475467" : "#D0D9E5");
            ThemeButton.Text = $"Fon: {theme}";
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            if (!_introCompleted)
            {
#if ANDROID
                if (Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.O)
                    CloseIntro();
#endif
            }

            if (!_restoringSession)
                _ = RestoreCloudSessionAsync();

            if (_reminderTimerStarted)
                return;

            _reminderTimerStarted = true;
            Dispatcher.StartTimer(TimeSpan.FromMinutes(1), () =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    await RefreshCloudDataAsync(showError: false);
                    await CheckRemindersAsync();
                });
                return true;
            });
            _ = CheckRemindersAsync();
        }

        private static List<WorkTask> LoadTasks()
        {
            var json = Preferences.Get(TaskStorageKey, string.Empty);
            if (string.IsNullOrWhiteSpace(json))
                return [];

            try
            {
                var tasks = JsonSerializer.Deserialize<List<WorkTask>>(json) ?? [];
                var migrated = false;
                foreach (var task in tasks)
                {
                    if (task.Assignees.Count == 0 && !string.IsNullOrWhiteSpace(task.Assignee))
                    {
                        task.Assignees.Add(task.Assignee);
                        migrated = true;
                    }

                    if (task.Submissions.Count == 0 && task.SubmittedAt.HasValue && !string.IsNullOrWhiteSpace(task.Assignee))
                    {
                        task.Submissions.Add(new TaskSubmission
                        {
                            Employee = task.Assignee,
                            FileName = task.SubmittedFileName ?? string.Empty,
                            FilePath = task.SubmittedFilePath ?? string.Empty,
                            SubmittedAt = task.SubmittedAt.Value
                        });
                        migrated = true;
                    }
                }

                if (migrated)
                    SaveTasks(tasks);
                return tasks;
            }
            catch (JsonException)
            {
                Preferences.Remove(TaskStorageKey);
                return [];
            }
        }

        private static List<UserAccount> LoadAccounts()
        {
            var json = Preferences.Get(AccountStorageKey, string.Empty);
            if (string.IsNullOrWhiteSpace(json))
                return [];

            try
            {
                return JsonSerializer.Deserialize<List<UserAccount>>(json) ?? [];
            }
            catch (JsonException)
            {
                Preferences.Remove(AccountStorageKey);
                return [];
            }
        }

        private void SaveAccounts() => Preferences.Set(AccountStorageKey, JsonSerializer.Serialize(_accounts));
        private static void SaveTasks(List<WorkTask> tasks) => Preferences.Set(TaskStorageKey, JsonSerializer.Serialize(tasks));
        private void SaveTasks() => SaveTasks(_tasks);

        private void ShowScreen()
        {
            var signedIn = _currentUser is not null;
            AuthPanel.IsVisible = !signedIn;
            WorkspacePanel.IsVisible = signedIn;
            LogoutButton.IsVisible = signedIn;
            NotificationsButton.IsVisible = signedIn;
            VoiceTestButton.IsVisible = signedIn;
            if (!signedIn)
            {
                AuthTitle.Text = "Agentlik ishini tartib bilan boshqaring";
                AuthSubtitle.Text = "Telefon raqamingiz bilan serverdagi hisobingizga kiring yoki tegishli ro'yxatdan o'tish usulini tanlang.";
                RegistrationInfoLabel.Text = _registrationAsEmployee
                    ? "Admin bergan server taklif kodini kiriting."
                    : "Tashkilotning birinchi administratorini serverda yarating.";
                RegistrationRoleLabel.Text = _registrationAsEmployee ? "Xodim profili" : "Administrator profili";
                BootstrapSecretEntry.IsVisible = !_registrationAsEmployee;
                RegisterMfyEntry.IsVisible = _registrationAsEmployee;
                RegisterTelegramEntry.IsVisible = _registrationAsEmployee;
                InviteCodeEntry.IsVisible = _registrationAsEmployee;
                EmployeeModeButton.BackgroundColor = _registrationAsEmployee ? Color.FromArgb("#087E8B") : Color.FromArgb("#EDF2F7");
                EmployeeModeButton.TextColor = _registrationAsEmployee ? Colors.White : Color.FromArgb("#344054");
                AdminModeButton.BackgroundColor = _registrationAsEmployee ? Color.FromArgb("#EDF2F7") : Color.FromArgb("#087E8B");
                AdminModeButton.TextColor = _registrationAsEmployee ? Color.FromArgb("#344054") : Colors.White;
                UpdateAuthTabs();
                return;
            }

            var isAdmin = _currentUser!.Role == AccountRole.Admin;
            WelcomeLabel.Text = _currentUser.Name;
            RoleLabel.Text = isAdmin ? "Administrator · ish jarayonini boshqarish" : $"Xodim · MFY: {_currentUser.Mfy}";
            InvitePanel.IsVisible = isAdmin;
            CreateTabButton.IsVisible = isAdmin;
            MonitorTabButton.IsVisible = isAdmin;
            EmployeeWorkspace.IsVisible = !isAdmin;
            AdminNavigation.IsVisible = isAdmin;
            TasksPanel.IsVisible = isAdmin;
            MonitorPanel.IsVisible = false;
            CreatePanel.IsVisible = false;
            EmployeeManagementPanel.IsVisible = false;
            TaskCountLabel.Text = $"{_tasks.Count(task => task.Assignees.Contains(_currentUser.Name))} ish";
            BuildAssigneeChoices();
            RefreshLists();
            if (isAdmin)
                ShowPanel(TasksPanel);
            else
                ShowEmployeeSection("Calendar");
        }

        private void UpdateAuthTabs()
        {
            LoginForm.IsVisible = !_showRegistration;
            RegisterForm.IsVisible = _showRegistration;
            LoginTabButton.BackgroundColor = _showRegistration ? Color.FromArgb("#EDF2F7") : Color.FromArgb("#087E8B");
            LoginTabButton.TextColor = _showRegistration ? Color.FromArgb("#344054") : Colors.White;
            RegisterTabButton.BackgroundColor = _showRegistration ? Color.FromArgb("#087E8B") : Color.FromArgb("#EDF2F7");
            RegisterTabButton.TextColor = _showRegistration ? Colors.White : Color.FromArgb("#344054");
        }

        private void ShowAuthError(string message)
        {
            _authErrorDismissal?.Cancel();
            _authErrorDismissal?.Dispose();
            var dismissal = new CancellationTokenSource();
            _authErrorDismissal = dismissal;
            AuthErrorLabel.Text = message;
            AuthErrorBanner.IsVisible = true;
            _ = DismissAuthErrorAfterDelayAsync(dismissal.Token);
        }

        private async Task DismissAuthErrorAfterDelayAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(6), cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                    AuthErrorBanner.IsVisible = false;
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void HideAuthError()
        {
            _authErrorDismissal?.Cancel();
            AuthErrorBanner.IsVisible = false;
        }

        private void OnDismissAuthErrorClicked(object? sender, EventArgs e) => HideAuthError();

        private void OnIntroMediaEnded(object? sender, EventArgs e) => CloseIntro();

        private void OnIntroMediaFailed(object? sender, MediaFailedEventArgs e)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                CloseIntro();
                ShowAuthError($"Kirish videosini ijro etib bo'lmadi: {e.ErrorMessage}");
            });
        }

        private void OnSkipIntroClicked(object? sender, EventArgs e) => CloseIntro();

        private void CloseIntro()
        {
            if (_introCompleted)
                return;

            _introCompleted = true;
            if (IntroMedia.CurrentState is MediaElementState.Playing or MediaElementState.Paused)
                IntroMedia.Stop();
            IntroOverlay.IsVisible = false;
            _ = CheckRemindersAsync();
        }

        private async Task AnimateAuthPressAsync(object? sender)
        {
            if (sender is VisualElement element)
            {
                await element.ScaleToAsync(0.97, 70, Easing.CubicOut);
                await element.ScaleToAsync(1, 120, Easing.CubicOut);
            }
        }

        private void OnAuthInputFocused(object? sender, FocusEventArgs e)
        {
            if (sender is Entry { Parent: Border border })
            {
                border.Stroke = Color.FromArgb("#087E8B");
                _ = border.ScaleToAsync(1.015, 100, Easing.CubicOut);
            }
        }

        private void OnAuthInputUnfocused(object? sender, FocusEventArgs e)
        {
            if (sender is Entry { Parent: Border border } entry)
            {
                if ((ReferenceEquals(entry, LoginPhoneEntry) || ReferenceEquals(entry, RegisterPhoneEntry)) && IsPhoneEntryValid(entry))
                {
                    var picker = ReferenceEquals(entry, LoginPhoneEntry) ? LoginCountryPicker : RegisterCountryPicker;
                    var code = GetSelectedCountryCode(picker);
                    entry.Text = FormatPhoneDigits(GetLocalPhoneDigits(entry.Text, code), code);
                }
                _ = border.ScaleToAsync(1, 100, Easing.CubicOut);
                border.Stroke = IsPhoneEntryValid(entry) ? Color.FromArgb("#12B76A") : Color.FromArgb("#D9E2EC");
            }
        }

        private async void OnLoginTabClicked(object? sender, EventArgs e)
        {
            await AnimateAuthPressAsync(sender);
            HideAuthError();
            _showRegistration = false;
            UpdateAuthTabs();
            ShowScreen();
        }

        private async void OnRegisterTabClicked(object? sender, EventArgs e)
        {
            await AnimateAuthPressAsync(sender);
            HideAuthError();
            _showRegistration = true;
            UpdateAuthTabs();
            ShowScreen();
        }

        private async void OnEmployeeModeClicked(object? sender, EventArgs e)
        {
            await AnimateAuthPressAsync(sender);
            HideAuthError();
            _registrationAsEmployee = true;
            _showRegistration = true;
            UpdateAuthTabs();
            ShowScreen();
        }

        private async void OnAdminModeClicked(object? sender, EventArgs e)
        {
            await AnimateAuthPressAsync(sender);
            HideAuthError();
            _registrationAsEmployee = false;
            _showRegistration = _accounts.Count == 0;
            UpdateAuthTabs();
            ShowScreen();
        }

        private async void OnRegisterClicked(object? sender, EventArgs e)
        {
            HideAuthError();
            var name = RegisterNameEntry.Text?.Trim() ?? string.Empty;
            var code = GetSelectedCountryCode(RegisterCountryPicker);
            var phone = NormalizePhone(RegisterPhoneEntry.Text, code);
            var mfy = RegisterMfyEntry.Text?.Trim() ?? string.Empty;
            var password = RegisterPasswordEntry.Text ?? string.Empty;
            var email = RegisterEmailEntry.Text?.Trim() ?? string.Empty;
            var telegram = RegisterTelegramEntry.Text?.Trim() ?? string.Empty;
            var isEmployee = _registrationAsEmployee;
            if (string.IsNullOrWhiteSpace(name)) { ShowAuthError("F.I.Sh. ni kiriting."); return; }
            if (!IsPhoneEntryValid(RegisterPhoneEntry)) { ShowAuthError("O'zbekiston raqami 9 ta mahalliy raqamdan iborat bo'lishi kerak."); return; }
            if (password.Length < 8) { ShowAuthError("Parol kamida 8 belgidan iborat bo'lsin."); return; }
            if (isEmployee && string.IsNullOrWhiteSpace(mfy)) { ShowAuthError("Xodim uchun MFY nomini kiriting."); return; }

            try
            {
                BootstrapSecretEntry.IsEnabled = false;
                ApiAccount remote;
                if (isEmployee)
                {
                    var invite = InviteCodeEntry.Text?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(invite)) { ShowAuthError("Admin bergan bir martalik server taklif kodini kiriting."); return; }
                    remote = await _api.RegisterEmployeeAsync(name, phone, password, invite, mfy, email, telegram);
                }
                else
                {
                    var secret = BootstrapSecretEntry.Text?.Trim() ?? string.Empty;
                    if (secret.Length < 32) { ShowAuthError("Render'dagi Bootstrap__Secret qiymatini kiriting (kamida 32 belgi)."); return; }
                    remote = await _api.BootstrapAdminAsync(name, phone, password, secret);
                }
                var account = MapAccount(remote);
                await LoadCloudDataAsync(account);
                SignIn(account);
                RegisterPasswordEntry.Text = string.Empty;
                BootstrapSecretEntry.Text = string.Empty;
                await DisplayAlertAsync("Hisob serverda yaratildi", isEmployee ? "Xodim hisobi yaratildi va serverga ulandi." : "Birinchi administrator serverda yaratildi. Maxfiy bootstrap sozlamasini Render'dan olib tashlang.", "Davom etish");
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
            {
                ShowAuthError(exception.Message);
            }
            finally { BootstrapSecretEntry.IsEnabled = true; }
        }

        private async void OnLoginClicked(object? sender, EventArgs e)
        {
            HideAuthError();
            var code = GetSelectedCountryCode(LoginCountryPicker);
            if (!IsPhoneEntryValid(LoginPhoneEntry)) { ShowAuthError("O'zbekiston raqami 9 ta mahalliy raqamdan iborat bo'lishi kerak."); return; }
            try
            {
                var remote = await _api.LoginAsync(NormalizePhone(LoginPhoneEntry.Text, code), LoginPasswordEntry.Text ?? string.Empty);
                var account = MapAccount(remote);
                if ((account.Role == AccountRole.Admin) == _registrationAsEmployee)
                {
                    await _api.LogoutAsync();
                    ShowAuthError("Tanlangan kabinet turi ushbu hisobga mos kelmaydi.");
                    return;
                }
                await LoadCloudDataAsync(account);
                LoginPasswordEntry.Text = string.Empty;
                SignIn(account);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
            {
                ShowAuthError(exception.Message);
            }
        }

        private async void OnForgotPasswordClicked(object? sender, EventArgs e)
        {
            HideAuthError();
            var method = await DisplayActionSheetAsync("Parolni tiklash usuli", "Bekor qilish", null, "Elektron pochta", "Telegram bot");
            if (method is not ("Elektron pochta" or "Telegram bot"))
                return;

            var code = GetSelectedCountryCode(LoginCountryPicker);
            var phone = NormalizePhone(LoginPhoneEntry.Text, code);
            var local = GetLocalPhoneDigits(LoginPhoneEntry.Text, code);
            var account = _accounts.FirstOrDefault(item => item.Phone == phone || item.Phone == local);
            if (account is null)
            {
                ShowAuthError("Avval hisobingizga tegishli telefon raqamini kiriting.");
                return;
            }

            if (method == "Elektron pochta" && string.IsNullOrWhiteSpace(account.Email))
            {
                ShowAuthError("Bu hisobda email kiritilmagan. Admin orqali tiklashni so'rang.");
                return;
            }
            if (method == "Telegram bot" && string.IsNullOrWhiteSpace(account.TelegramUsername))
            {
                ShowAuthError("Bu hisobga Telegram username biriktirilmagan.");
                return;
            }

            ShowAuthError("Tiklash usuli tanlandi, ammo kod yuborish uchun email xizmati yoki Telegram bot serveri hali ulanmagan.");
        }

        private static string GetSelectedCountryCode(Picker picker)
        {
            var selected = picker.SelectedItem?.ToString();
            var plus = selected?.LastIndexOf('+') ?? -1;
            return plus >= 0 ? new string(selected![plus..].Where(char.IsDigit).ToArray()) : "998";
        }

        private static string GetLocalPhoneDigits(string? phone, string countryCode) => PhoneNumbers.LocalDigits(phone, countryCode);

        private static string NormalizePhone(string? phone, string countryCode)
        {
            var prefix = new string(countryCode.Where(char.IsDigit).ToArray());
            return prefix + GetLocalPhoneDigits(phone, countryCode);
        }

        private static string FormatPhoneDigits(string digits, string countryCode)
        {
            if (countryCode == "998" && digits.Length > 2)
            {
                var first = digits[..2];
                var rest = digits[2..];
                if (rest.Length > 3)
                    rest = rest[..3] + "-" + rest[3..];
                if (rest.Length > 6)
                    rest = rest[..6] + "-" + rest[6..];
                return $"({first}) {rest}";
            }

            return string.Join(" ", Enumerable.Range(0, (digits.Length + 2) / 3).Select(index => digits.Substring(index * 3, Math.Min(3, digits.Length - index * 3))));
        }

        private bool IsPhoneEntryValid(Entry? entry)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Text))
                return false;
            var isLogin = ReferenceEquals(entry, LoginPhoneEntry);
            var code = GetSelectedCountryCode(isLogin ? LoginCountryPicker : RegisterCountryPicker);
            return PhoneNumbers.IsValid(entry.Text, code);
        }

        private void OnPhoneEntryTextChanged(object? sender, TextChangedEventArgs e)
        {
            if (sender is not Entry entry)
                return;

            var isLogin = ReferenceEquals(entry, LoginPhoneEntry);
            var border = isLogin ? LoginPhoneBorder : RegisterPhoneBorder;
            border.Stroke = IsPhoneEntryValid(entry) ? Color.FromArgb("#12B76A") : Color.FromArgb("#D9E2EC");
        }

        private void OnPhoneCountryChanged(object? sender, EventArgs e)
        {
            OnPhoneEntryTextChanged(LoginPhoneEntry, new TextChangedEventArgs(LoginPhoneEntry.Text, LoginPhoneEntry.Text));
            OnPhoneEntryTextChanged(RegisterPhoneEntry, new TextChangedEventArgs(RegisterPhoneEntry.Text, RegisterPhoneEntry.Text));
        }

        private void OnToggleLoginPasswordClicked(object? sender, EventArgs e)
        {
            LoginPasswordEntry.IsPassword = !LoginPasswordEntry.IsPassword;
            LoginPasswordEyeButton.Text = LoginPasswordEntry.IsPassword ? "👁" : "🙈";
        }

        private void OnToggleRegisterPasswordClicked(object? sender, EventArgs e)
        {
            RegisterPasswordEntry.IsPassword = !RegisterPasswordEntry.IsPassword;
            RegisterPasswordEyeButton.Text = RegisterPasswordEntry.IsPassword ? "👁" : "🙈";
        }

        private static string HashPassword(string password, byte[] salt) =>
            Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, 32));

        private static bool VerifyPassword(string password, UserAccount account)
        {
            try
            {
                var salt = Convert.FromBase64String(account.PasswordSalt);
                var expected = Convert.FromBase64String(account.PasswordHash);
                var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, expected.Length);
                return CryptographicOperations.FixedTimeEquals(actual, expected);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private void SignIn(UserAccount account)
        {
            HideAuthError();
            _currentUser = account;
            Preferences.Set(SessionStorageKey, account.Phone);
            ShowScreen();
            _ = CheckRemindersAsync();
        }

        private UserAccount MapAccount(ApiAccount account) => new()
        {
            Id = account.Id,
            Name = account.Name,
            Phone = account.Phone,
            Role = account.Role,
            Mfy = account.Mfy,
            Email = account.Email,
            TelegramUsername = account.TelegramUsername
        };

        private async Task LoadCloudDataAsync(UserAccount signedIn)
        {
            _accounts.Clear();
            _accounts.Add(signedIn);
            if (signedIn.Role == AccountRole.Admin)
            {
                var employees = await _api.GetEmployeesAsync();
                _accounts.AddRange(employees.Select(employee => new UserAccount { Id = employee.Id, Name = employee.Name, Role = AccountRole.Employee }));
            }
            var remoteTasks = await _api.GetTasksAsync();
            _tasks.Clear();
            foreach (var task in remoteTasks)
            {
                _tasks.Add(new WorkTask
                {
                    Id = task.Id.ToString("N"),
                    Title = task.Title,
                    Description = task.Description,
                    DueAt = DateTime.SpecifyKind(task.DueAt, DateTimeKind.Utc).ToLocalTime(),
                    RequiredExtension = task.RequiredExtension,
                    ReminderIntervalMinutes = OverdueReminderMinutes,
                    Assignees = task.Assignees.Select(assignee => assignee.Name).Distinct().ToList(),
                    AssigneeIds = task.Assignees.ToDictionary(assignee => assignee.Name, assignee => assignee.Id),
                    ReminderStates = task.Assignees.Select(assignee => new EmployeeReminderState { Employee = assignee.Name }).ToList()
                });
            }
            BuildAssigneeChoices();
        }

        private async Task RefreshCloudDataAsync(bool showError)
        {
            if (_refreshingCloudData || _currentUser is null) return;
            _refreshingCloudData = true;
            try
            {
                await LoadCloudDataAsync(_currentUser);
                RefreshLists();
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
            {
                if (showError) ShowAuthError($"Server bilan sinxronlash amalga oshmadi: {exception.Message}");
            }
            finally { _refreshingCloudData = false; }
        }

        private async Task RestoreCloudSessionAsync()
        {
            if (_restoringSession) return;
            _restoringSession = true;
            try
            {
                if (!await _api.HasSessionAsync()) return;
                var remote = await _api.GetCurrentAccountAsync();
                var account = MapAccount(remote);
                await LoadCloudDataAsync(account);
                SignIn(account);
            }
            catch (HttpRequestException exception) when (exception.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                _api.ClearSession();
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
            {
                ShowAuthError($"Server sessiyasini tekshirib bo'lmadi: {exception.Message}");
            }
            finally { _restoringSession = false; }
        }

        private async void OnLogoutClicked(object? sender, EventArgs e)
        {
            try { await _api.LogoutAsync(); }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException) { ShowAuthError(exception.Message); }
            Preferences.Remove(SessionStorageKey);
            _currentUser = null;
            LoginPasswordEntry.Text = string.Empty;
            ShowScreen();
        }

        private async void OnGenerateInviteClicked(object? sender, EventArgs e)
        {
            if (_currentUser?.Role != AccountRole.Admin) return;
            try
            {
                var code = await _api.CreateInviteAsync();
                InviteCodeDisplay.Text = code;
                await Clipboard.Default.SetTextAsync(code);
                await DisplayAlertAsync("Taklif kodi tayyor", "Server yaratgan bir martalik kod 24 soat amal qiladi va bir xodimga ishlatiladi. Kod nusxalandi.", "Tushunarli");
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
            {
                await DisplayAlertAsync("Kod yaratilmadi", exception.Message, "Yopish");
            }
        }

        private void BuildAssigneeChoices()
        {
            AssigneesList.Children.Clear();
            _assigneeChecks.Clear();
            if (_currentUser?.Role != AccountRole.Admin)
                return;

            var employees = _accounts.Where(account => account.Role == AccountRole.Employee).ToList();
            foreach (var employee in employees)
            {
                var checkBox = new CheckBox { VerticalOptions = LayoutOptions.Center };
                var row = new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children = { checkBox, new Label { Text = employee.Name, FontSize = 14, VerticalTextAlignment = TextAlignment.Center, TextColor = Color.FromArgb("#14213D") } }
                };
                AssigneesList.Children.Add(row);
                _assigneeChecks.Add((employee.Name, checkBox));
            }

            if (employees.Count == 0)
                AssigneesList.Children.Add(EmptyLabel("Avval admin panelidan taklif kodi yarating va xodim ro'yxatdan o'tsin."));

            EmployeeManagementList.Children.Clear();
            foreach (var employee in employees)
            {
                var profileCard = new VerticalStackLayout { Spacing = 6 };
                profileCard.Add(new Label { Text = $"{employee.Phone} · Telegram: {(string.IsNullOrWhiteSpace(employee.TelegramUsername) ? "kiritilmagan" : employee.TelegramUsername)}", FontSize = 11, TextColor = Color.FromArgb("#667085") });
                var nameEntry = new Entry { Text = employee.Name, Placeholder = "Xodim F.I.Sh." };
                var mfyEntry = new Entry { Text = employee.Mfy, Placeholder = "MFY" };
                var passwordEntry = new Entry { Placeholder = "Yangi parol (ixtiyoriy)", IsPassword = true };
                var editButton = new Button { Text = "Profilni saqlash / parolni yangilash", FontSize = 11, Padding = new Thickness(9, 6), BackgroundColor = Color.FromArgb("#EDF2F7"), TextColor = Color.FromArgb("#344054") };
                editButton.Clicked += async (_, _) => await EditEmployeeAsync(employee, nameEntry, mfyEntry, passwordEntry);
                profileCard.Add(nameEntry);
                profileCard.Add(mfyEntry);
                profileCard.Add(passwordEntry);
                profileCard.Add(editButton);
                EmployeeManagementList.Children.Add(CreateCard(profileCard));
            }
        }

        private async Task EditEmployeeAsync(UserAccount employee, Entry nameEntry, Entry mfyEntry, Entry passwordEntry)
        {
            var name = nameEntry.Text?.Trim() ?? string.Empty;
            var mfy = mfyEntry.Text?.Trim() ?? string.Empty;
            var newPassword = passwordEntry.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(mfy))
            {
                await DisplayAlertAsync("Ma'lumot yetishmaydi", "Xodimning F.I.Sh. va MFY maydonlarini to'ldiring.", "Tushunarli");
                return;
            }
            if (!string.IsNullOrEmpty(newPassword) && newPassword.Length < 8)
            {
                await DisplayAlertAsync("Parol juda qisqa", "Yangi parol kamida 8 belgidan iborat bo'lishi kerak.", "Yopish");
                return;
            }

            if (!RenameEmployee(employee.Name, name))
                return;
            employee.Name = name;
            employee.Mfy = mfy;
            if (!string.IsNullOrEmpty(newPassword))
                SetPassword(employee, newPassword);
            SaveAccounts();
            SaveTasks();
            RefreshLists();
            await DisplayAlertAsync("Xodim profili saqlandi", "Xodimning ismi va MFY yangilandi. Yangi parol kiritilgan bo'lsa, parol ham almashtirildi.", "Yopish");
        }

        private bool RenameEmployee(string oldName, string newName)
        {
            if (oldName == newName)
                return true;
            if (_accounts.Any(account => account.Role == AccountRole.Employee && account.Name == newName))
            {
                MainThread.BeginInvokeOnMainThread(async () => await DisplayAlertAsync("Ism band", "Bu ismli xodim allaqachon bor.", "Yopish"));
                return false;
            }

            foreach (var task in _tasks)
            {
                for (var index = 0; index < task.Assignees.Count; index++)
                    if (task.Assignees[index] == oldName)
                        task.Assignees[index] = newName;
                foreach (var submission in task.Submissions.Where(item => item.Employee == oldName))
                    submission.Employee = newName;
            }
            return true;
        }

        private void RefreshLists()
        {
            if (_currentUser is null)
                return;

            TasksList.Children.Clear();
            var assignedTasks = _tasks.Where(task => task.Assignees.Contains(_currentUser.Name)).OrderBy(task => task.DueAt).ToList();
            if (assignedTasks.Count == 0)
                TasksList.Children.Add(EmptyLabel("Sizga topshiriq biriktirilmagan. Yangi vazifalar paydo bo'lganda shu yerda ko'rasiz."));

            foreach (var task in assignedTasks)
                TasksList.Children.Add(CreateTaskCard(task));

            MonitorList.Children.Clear();
            var reportTasks = _currentUser.Role == AccountRole.Admin ? _tasks : assignedTasks;
            var totalAssignments = reportTasks.Sum(task => task.Assignees.Count);
            var completedAssignments = reportTasks.Sum(task => task.Assignees.Count(employee => FindSubmission(task, employee)?.Status == SubmissionStatus.Accepted));
            var overdueAssignments = reportTasks.Sum(task => task.Assignees.Count(employee => task.DueAt < DateTime.Now && (FindSubmission(task, employee) is null || FindSubmission(task, employee)?.Status == SubmissionStatus.Returned)));
            var pendingReviews = reportTasks.Sum(task => task.Submissions.Count(submission => submission.Status == SubmissionStatus.Pending));
            var acceptedReports = reportTasks.Sum(task => task.Submissions.Count(submission => submission.Status == SubmissionStatus.Accepted));
            var returnedReports = reportTasks.Sum(task => task.Submissions.Count(submission => submission.Status == SubmissionStatus.Returned));
            MonitorSummary.Text = $"Topshiriq biriktirish: {totalAssignments}  ·  Qabul qilingan: {acceptedReports}  ·  Tekshirilmoqda: {pendingReviews}  ·  Qaytarilgan: {returnedReports}  ·  Kechikkan: {overdueAssignments}";
            BuildEmployeeSummaryTable(reportTasks);
            RenderCalendarTasks(CalendarDatePicker.Date ?? DateTime.Today);
            MonitorList.Children.Clear();
            if (reportTasks.Count == 0)
                MonitorList.Children.Add(EmptyLabel("Hisobot ko'rsatish uchun topshiriq yo'q."));
            foreach (var task in reportTasks.OrderBy(task => task.DueAt))
                MonitorList.Children.Add(CreateMonitorCard(task));

            TaskCountLabel.Text = $"{assignedTasks.Count} ish";
            RefreshNotificationButton();
        }

        private static Label EmptyLabel(string text) => new()
        {
            Text = text,
            FontSize = 13,
            TextColor = Color.FromArgb("#667085"),
            Margin = new Thickness(0, 4)
        };

        private void BuildEmployeeSummaryTable(IReadOnlyCollection<WorkTask> reportTasks)
        {
            MonitorTable.Children.Clear();
            MonitorTable.ColumnDefinitions.Clear();
            MonitorTable.RowDefinitions.Clear();
            var employees = _currentUser?.Role == AccountRole.Admin
                ? _accounts.Where(account => account.Role == AccountRole.Employee).ToList()
                : _accounts.Where(account => account.Phone == _currentUser?.Phone).ToList();
            var headers = new[] { "Xodim", "Berildi", "Yubordi", "Qabul", "Tekshiruv", "Qaytdi", "Bajarilmadi" };
            var widths = new[] { 145, 75, 75, 75, 85, 75, 95 };
            for (var index = 0; index < headers.Length; index++)
                MonitorTable.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(widths[index])));
            MonitorTable.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var row = 0; row < Math.Max(1, employees.Count); row++)
                MonitorTable.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var column = 0; column < headers.Length; column++)
                AddTableCell(MonitorTable, column, 0, headers[column], "#087E8B", "#FFFFFF", true);

            if (employees.Count == 0)
            {
                AddTableCell(MonitorTable, 0, 1, "Xodimlar hali ro'yxatdan o'tmagan", "#F5F7FB", "#667085", false);
                return;
            }

            for (var row = 0; row < employees.Count; row++)
            {
                var employee = employees[row];
                var assignments = reportTasks.SelectMany(task => task.Assignees
                    .Where(name => name == employee.Name)
                    .Select(name => (Task: task, Submission: FindSubmission(task, name)))).ToList();
                var values = new[]
                {
                    employee.Name,
                    assignments.Count.ToString(),
                    assignments.Count(item => item.Submission is not null).ToString(),
                    assignments.Count(item => item.Submission?.Status == SubmissionStatus.Accepted).ToString(),
                    assignments.Count(item => item.Submission?.Status == SubmissionStatus.Pending).ToString(),
                    assignments.Count(item => item.Submission?.Status == SubmissionStatus.Returned).ToString(),
                    assignments.Count(item => item.Submission is null || item.Submission.Status == SubmissionStatus.Returned).ToString()
                };
                var background = row % 2 == 0 ? "#F5F7FB" : "#FFFFFF";
                for (var column = 0; column < values.Length; column++)
                    AddTableCell(MonitorTable, column, row + 1, values[column], background, "#344054", column == 0);
            }
        }

        private static void AddTableCell(Grid table, int column, int row, string text, string background, string foreground, bool bold)
        {
            var label = new Label
            {
                Text = text,
                FontSize = 12,
                FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
                TextColor = Color.FromArgb(foreground),
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.WordWrap
            };
            var border = new Border
            {
                Content = label,
                Padding = new Thickness(8, 10),
                BackgroundColor = Color.FromArgb(background),
                Stroke = Color.FromArgb("#E8EDF3"),
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 }
            };
            Grid.SetColumn(border, column);
            Grid.SetRow(border, row);
            table.Children.Add(border);
        }

        private void RefreshNotificationButton()
        {
            if (_currentUser is null)
                return;
            var count = _currentUser.Role == AccountRole.Admin
                ? _tasks.Sum(task => task.Submissions.Count(submission => submission.Status == SubmissionStatus.Pending))
                : _tasks.Where(task => task.Assignees.Contains(_currentUser.Name))
                    .Sum(task => task.Submissions.Count(submission => submission.Employee == _currentUser.Name && !submission.NotificationSeen && submission.Status is SubmissionStatus.Accepted or SubmissionStatus.Returned));
            NotificationsButton.Text = $"🔔 {count}";
        }

        private async void OnNotificationsClicked(object? sender, EventArgs e)
        {
            if (_currentUser is null)
                return;
            if (_currentUser.Role == AccountRole.Admin)
            {
                var pending = _tasks.Sum(task => task.Submissions.Count(submission => submission.Status == SubmissionStatus.Pending));
                await DisplayAlertAsync("Ko'rib chiqilishi kerak", $"Admin tasdiqini kutayotgan {pending} ta hisobot bor.", "Yopish");
                ShowPanel(MonitorPanel);
                return;
            }

            var employeeSubmissions = _tasks.SelectMany(task => task.Submissions
                .Where(submission => submission.Employee == _currentUser.Name && !submission.NotificationSeen && submission.Status is SubmissionStatus.Accepted or SubmissionStatus.Returned)
                .Select(submission => (task.Title, Submission: submission))).ToList();
            if (employeeSubmissions.Count == 0)
            {
                await DisplayAlertAsync("Bildirishnomalar", "Yangi bildirishnoma yo'q.", "Yopish");
                return;
            }

            var messages = employeeSubmissions.Select(item => $"{item.Title}: {StatusLabel(item.Submission.Status)}{(string.IsNullOrWhiteSpace(item.Submission.ReviewComment) ? string.Empty : $" — Izoh: {item.Submission.ReviewComment}")}");
            await DisplayAlertAsync("Topshiriq bo'yicha javob", string.Join(Environment.NewLine + Environment.NewLine, messages), "Tushunarli");
            foreach (var item in employeeSubmissions)
                item.Submission.NotificationSeen = true;
            SaveTasks();
            RefreshLists();
        }

        private View CreateTaskCard(WorkTask task)
        {
            var submission = FindSubmission(task, _currentUser!.Name);
            var overdue = submission is null && task.DueAt < DateTime.Now;
            var card = new VerticalStackLayout { Spacing = 9 };
            var badgeText = submission is not null ? StatusLabel(submission.Status) : overdue ? "Kechikkan" : "Yangi";
            var badgeBackground = submission?.Status switch
            {
                SubmissionStatus.Accepted => "#E7F7F1",
                SubmissionStatus.Returned => "#FFF1E8",
                SubmissionStatus.Pending => "#EEF4FF",
                _ => overdue ? "#FFF1E8" : "#EEF4FF"
            };
            var badgeForeground = submission?.Status switch
            {
                SubmissionStatus.Accepted => "#137A55",
                SubmissionStatus.Returned => "#B54708",
                SubmissionStatus.Pending => "#2459A6",
                _ => overdue ? "#B54708" : "#2459A6"
            };
            card.Add(new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                ColumnSpacing = 8,
                Children =
                {
                    new Label { Text = task.Title, FontSize = 17, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#14213D"), VerticalOptions = LayoutOptions.Center },
                    CreateStatusBadge(badgeText, badgeBackground, badgeForeground),
                }
            });
            if (!string.IsNullOrWhiteSpace(task.Description))
                card.Add(new Label { Text = task.Description, FontSize = 13, TextColor = Color.FromArgb("#475467") });

            card.Add(new Label { Text = $"TOPSHIRISH MUDDATI   {task.DueAt:dd.MM.yyyy}  ·  {task.DueAt:HH:mm}", FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#475467") });
            card.Add(new Label { Text = $"Qabul qilinadigan format: {(task.RequiredExtension == "*" ? "Barcha fayllar" : task.RequiredExtension)}", FontSize = 12, TextColor = Color.FromArgb("#667085") });
            if (task.ExcelTemplatePath is not null && File.Exists(task.ExcelTemplatePath))
            {
                var templateButton = new Button { Text = "Excel shablonni yuklab olish", BackgroundColor = Color.FromArgb("#EAF0F5"), TextColor = Color.FromArgb("#344054"), FontSize = 12 };
                templateButton.Clicked += async (_, _) => await ShareFileAsync(task.ExcelTemplatePath, task.ExcelTemplateName ?? "Topshiriq shabloni.xlsx");
                card.Add(templateButton);
            }

            if (submission is not null)
            {
                var statusColor = submission.Status switch { SubmissionStatus.Accepted => "#137A55", SubmissionStatus.Returned => "#B54708", _ => "#2459A6" };
                card.Add(new Label { Text = $"Holati: {StatusLabel(submission.Status)} · {submission.FileName}", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb(statusColor) });
                if (!string.IsNullOrWhiteSpace(submission.ReviewComment))
                    card.Add(new Label { Text = $"Admin izohi: {submission.ReviewComment}", FontSize = 12, TextColor = Color.FromArgb("#B54708") });
                if (submission.Status == SubmissionStatus.Returned)
                {
                    var retryButton = new Button { Text = "Tuzatib qayta topshirish", BackgroundColor = Color.FromArgb("#087E8B"), FontSize = 13 };
                    retryButton.Clicked += async (_, _) => await SubmitFileAsync(task, CaptureKind.File);
                    card.Add(retryButton);
                }
                else
                {
                    var downloadButton = new Button { Text = "Yuborilgan faylni olish", BackgroundColor = Color.FromArgb("#EAF0F5"), TextColor = Color.FromArgb("#344054"), FontSize = 12 };
                    downloadButton.Clicked += async (_, _) => await ShareFileAsync(submission.FilePath, submission.FileName);
                    card.Add(downloadButton);
                }
            }
            else
            {
                var fileButton = new Button { Text = "Faylni tanlash va topshirish", BackgroundColor = Color.FromArgb("#087E8B"), FontSize = 13 };
                fileButton.Clicked += async (_, _) => await SubmitFileAsync(task, CaptureKind.File);
                card.Add(fileButton);
                if (AllowsPhoto(task.RequiredExtension))
                {
                    var photoButton = new Button { Text = "Kameradan rasm olish", BackgroundColor = Color.FromArgb("#EEF4FF"), TextColor = Color.FromArgb("#2459A6"), FontSize = 12 };
                    photoButton.Clicked += async (_, _) => await SubmitFileAsync(task, CaptureKind.Photo);
                    card.Add(photoButton);
                }

                if (AllowsVideo(task.RequiredExtension))
                {
                    var videoButton = new Button { Text = "Kameradan video olish", BackgroundColor = Color.FromArgb("#EEF4FF"), TextColor = Color.FromArgb("#2459A6"), FontSize = 12 };
                    videoButton.Clicked += async (_, _) => await SubmitFileAsync(task, CaptureKind.Video);
                    card.Add(videoButton);
                }
            }
            return CreateCard(card);
        }

        private View CreateMonitorCard(WorkTask task)
        {
            var card = new VerticalStackLayout { Spacing = 7 };
            card.Add(new Label { Text = task.Title, FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#14213D") });
            card.Add(new Label { Text = $"Muddat: {task.DueAt:dd.MM.yyyy HH:mm}  ·  10 daqiqa oldin, kechiksa har 15 daqiqada eslatma", FontSize = 12, TextColor = Color.FromArgb("#667085") });
            foreach (var employee in task.Assignees)
            {
                var submission = FindSubmission(task, employee);
                var overdue = submission is null && task.DueAt < DateTime.Now;
                var status = submission is not null ? StatusLabel(submission.Status) : overdue ? "Muddat o'tdi · topshirmagan" : "Bajarilishi kutilmoqda";
                var color = submission?.Status switch
                {
                    SubmissionStatus.Accepted => "#137A55",
                    SubmissionStatus.Returned => "#B54708",
                    SubmissionStatus.Pending => "#2459A6",
                    _ => overdue ? "#B54708" : "#667085"
                };
                card.Add(new Label { Text = $"{employee}  —  {status}{(submission is null ? string.Empty : $" · {submission.FileName}")}", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb(color) });
                if (submission is null)
                    continue;

                if (!string.IsNullOrWhiteSpace(submission.ReviewComment))
                    card.Add(new Label { Text = $"Izoh: {submission.ReviewComment}", FontSize = 12, TextColor = Color.FromArgb("#B54708") });
                var downloadButton = new Button { Text = $"{employee} faylini yuklab olish", BackgroundColor = Color.FromArgb("#EAF0F5"), TextColor = Color.FromArgb("#344054"), FontSize = 11 };
                downloadButton.Clicked += async (_, _) => await ShareFileAsync(submission.FilePath, submission.FileName);
                card.Add(downloadButton);

                if (_currentUser?.Role == AccountRole.Admin && submission.Status == SubmissionStatus.Pending)
                {
                    var actions = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 7 };
                    var acceptButton = new Button { Text = "Qabul qilish", BackgroundColor = Color.FromArgb("#137A55"), FontSize = 12 };
                    acceptButton.Clicked += async (_, _) => await ReviewSubmissionAsync(task, submission, accept: true);
                    var returnButton = new Button { Text = "Izoh bilan qaytarish", BackgroundColor = Color.FromArgb("#FFF1E8"), TextColor = Color.FromArgb("#B54708"), FontSize = 12 };
                    returnButton.Clicked += async (_, _) => await ReviewSubmissionAsync(task, submission, accept: false);
                    actions.Add(acceptButton);
                    actions.Add(returnButton, 1);
                    card.Add(actions);
                }
            }
            return CreateCard(card);
        }

        private async Task ReviewSubmissionAsync(WorkTask task, TaskSubmission submission, bool accept)
        {
            var comment = string.Empty;
            if (!accept)
            {
                comment = (await DisplayPromptAsync("Tuzatish izohi", "Xodimga nima noto'g'ri ekanini va nimani tuzatishni yozing.", "Qaytarish", "Bekor qilish", maxLength: 500))?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(comment))
                    return;
            }
            else
            {
                var confirmation = await DisplayAlertAsync("Hisobotni qabul qilish", $"{submission.Employee} yuborgan '{submission.FileName}' faylini qabul qilasizmi?", "Qabul qilish", "Bekor qilish");
                if (!confirmation)
                    return;
            }

            submission.Status = accept ? SubmissionStatus.Accepted : SubmissionStatus.Returned;
            submission.ReviewComment = comment;
            submission.ReviewedAt = DateTime.Now;
            submission.NotificationSeen = false;
            SaveTasks();
            RefreshLists();
            await DisplayAlertAsync(accept ? "Hisobot qabul qilindi" : "Hisobot qaytarildi", accept
                ? "Xodim keyingi kirganda qabul qilingan holatini ko'radi."
                : "Xodim izohni ko'rib, faylni tuzatib qayta topshirishi mumkin.", "Yopish");
        }

        private async Task ShareFileAsync(string path, string fileName)
        {
            if (!File.Exists(path))
            {
                await DisplayAlertAsync("Fayl topilmadi", "Fayl bu qurilmada mavjud emas. Eslatma: demo rejimida fayllar faqat topshirilgan qurilmada saqlanadi.", "Yopish");
                return;
            }

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = fileName,
                File = new ShareFile(path)
            });
        }

        private async void OnAttachExcelTemplateClicked(object? sender, EventArgs e)
        {
            try
            {
                var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Excel shablonni tanlang" });
                if (file is null)
                    return;
                if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    await DisplayAlertAsync("Excel fayl kerak", "Faqat .xlsx formatidagi Excel shablonni biriktirish mumkin.", "Yopish");
                    return;
                }

                var destination = Path.Combine(FileSystem.AppDataDirectory, $"template_{Guid.NewGuid():N}.xlsx");
                await using (var source = await file.OpenReadAsync())
                await using (var target = File.Create(destination))
                    await source.CopyToAsync(target);
                var templateRows = SpreadsheetService.ReadFirstSheet(destination);
                if (templateRows.Count == 0)
                {
                    File.Delete(destination);
                    await DisplayAlertAsync("Excel shablon bo'sh", "Birinchi varaqda jadval satrlari bo'lgan .xlsx fayl tanlang.", "Yopish");
                    return;
                }
                _excelTemplatePath = destination;
                _excelTemplateName = Path.GetFileName(file.FileName);
                ExcelTemplateLabel.Text = $"Biriktirildi: {_excelTemplateName}";
                var xlsxIndex = Array.IndexOf(AllowedExtensions, ".xlsx");
                if (xlsxIndex >= 0)
                    ExtensionPicker.SelectedIndex = xlsxIndex;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
            {
                await DisplayAlertAsync("Excel shablonni ochib bo'lmadi", exception.Message, "Yopish");
            }
        }

        private async void OnExportReportClicked(object? sender, EventArgs e)
        {
            var submissions = _tasks.SelectMany(task => task.Submissions
                .Where(submission => string.Equals(Path.GetExtension(submission.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
                .Select(submission => (submission.Employee, task.Title, StatusLabel(submission.Status), submission.ReviewComment, submission.FilePath))).ToList();
            if (submissions.Count == 0)
            {
                await DisplayAlertAsync("Excel hisobot yo'q", "Umumlashtirish uchun xodimlardan .xlsx formatidagi hisobotlar topshirilishi kerak.", "Yopish");
                return;
            }

            try
            {
                var output = Path.Combine(FileSystem.CacheDirectory, $"MosyAgentlik_Hisobot_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
                await SpreadsheetService.CreateCombinedReportAsync(submissions, output);
                await ShareFileAsync(output, Path.GetFileName(output));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or System.Xml.XmlException)
            {
                await DisplayAlertAsync("Hisobotni tayyorlab bo'lmadi", exception.Message, "Yopish");
            }
        }

        private static Border CreateStatusBadge(string text, string background, string foreground) => new()
        {
            Content = new Label { Text = text, FontSize = 10, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb(foreground), VerticalTextAlignment = TextAlignment.Center },
            Padding = new Thickness(9, 5),
            BackgroundColor = Color.FromArgb(background),
            Stroke = Colors.Transparent,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            VerticalOptions = LayoutOptions.Center
        };

        private static Border CreateCard(View content) => new()
        {
            Content = content,
            Padding = 14,
            BackgroundColor = Color.FromArgb("#FAFBFD"),
            Stroke = Color.FromArgb("#E8EDF3"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 }
        };

        private static TaskSubmission? FindSubmission(WorkTask task, string employee) => task.Submissions.FirstOrDefault(submission => submission.Employee == employee);
        private static string StatusLabel(string status) => status switch
        {
            SubmissionStatus.Accepted => "Qabul qilindi",
            SubmissionStatus.Returned => "Tuzatish uchun qaytarildi",
            _ => "Admin tekshiruvida"
        };
        private static bool AllowsPhoto(string extension) => extension == "*" || extension is ".jpg" or ".jpeg" or ".png";
        private static bool AllowsVideo(string extension) => extension == "*" || extension == ".mp4";

        private async void OnVoiceTestClicked(object? sender, EventArgs e)
        {
            await TestReminderAsync();
        }

        private async void OnTestReminderSettingsClicked(object? sender, EventArgs e)
        {
            await TestReminderAsync();
        }

        private async Task TestReminderAsync()
        {
            try
            {
                await PlayReminderAsync(ReminderClip.NewTask);
            }
            catch (Exception exception) when (exception is FeatureNotSupportedException or InvalidOperationException or IOException)
            {
                await DisplayAlertAsync("Sinov muvaffaqiyatsiz", $"Ovoz yoki vibratsiyani ishga tushirib bo'lmadi: {exception.Message}", "Yopish");
            }
        }

        private async void OnSaveReminderSettingsClicked(object? sender, EventArgs e)
        {
            if (_currentUser?.Role != AccountRole.Employee)
                return;

            if (ReminderModePicker.SelectedIndex < 0 || ReminderTonePicker.SelectedIndex < 0)
            {
                await DisplayAlertAsync("Tanlov kerak", "Ogohlantirish usuli va ohang turini tanlang.", "Yopish");
                return;
            }

            Preferences.Set(ReminderModeKeyPrefix + _currentUser.Phone, ReminderModes[ReminderModePicker.SelectedIndex]);
            Preferences.Set(ReminderToneKeyPrefix + _currentUser.Phone, ReminderTones[ReminderTonePicker.SelectedIndex]);
            await DisplayAlertAsync("Saqlandi", "Ogohlantirish tanlovlaringiz saqlandi.", "Yaxshi");
        }

        private async Task PlayReminderAsync(ReminderClip clip)
        {
            await _reminderPlaybackLock.WaitAsync();
            try
            {
                var mode = _currentUser is null ? ReminderModes[0] : Preferences.Get(ReminderModeKeyPrefix + _currentUser.Phone, ReminderModes[0]);
                var usesTone = mode is "Ogohlantirish ohangi" or "Ohang + vibratsiya";
                var usesVibration = mode is "Faqat vibratsiya" or "Madina + vibratsiya" or "Ohang + vibratsiya";
                var tone = _currentUser is null ? ReminderTones[1] : Preferences.Get(ReminderToneKeyPrefix + _currentUser.Phone, ReminderTones[1]);

                if (usesVibration)
                    Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(900));

                if (mode == "Faqat vibratsiya")
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(900));
                    return;
                }

                var fileName = usesTone ? GetToneFileName(tone) : GetPromptFileName(clip);
                await PlayPackagedAudioAsync(fileName);
            }
            finally
            {
                _reminderPlaybackLock.Release();
            }
        }

        private static string GetPromptFileName(ReminderClip clip) => clip switch
        {
            ReminderClip.NewTask => "new_task.wav",
            ReminderClip.DueSoon => "due_soon.wav",
            ReminderClip.Overdue => "overdue.wav",
            _ => "all_done.wav"
        };

        private static string GetToneFileName(string tone) => tone switch
        {
            "Yumshoq" => "tone_soft.wav",
            "Kuchli" => "tone_strong.wav",
            _ => "tone_double.wav"
        };

        private static async Task PlayPackagedAudioAsync(string fileName)
        {
            var audioPath = Path.Combine(FileSystem.CacheDirectory, fileName);
            if (!File.Exists(audioPath))
            {
                await using var asset = await FileSystem.OpenAppPackageFileAsync($"Voice/{fileName}");
                await using var destination = File.Create(audioPath);
                await asset.CopyToAsync(destination);
            }

#if ANDROID
            var player = new Android.Media.MediaPlayer();
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            player.Completion += (_, _) => completion.TrySetResult();
            player.Error += (_, args) => completion.TrySetException(new InvalidOperationException($"Audio ijro xatosi: {args.What}/{args.Extra}"));
            try
            {
                player.SetDataSource(audioPath);
                player.Prepare();
                player.Start();
                await completion.Task;
            }
            finally
            {
                player.Release();
                player.Dispose();
            }
#elif WINDOWS
            var played = await Task.Run(() => PlaySound(audioPath, IntPtr.Zero, 0x00020000));
            if (!played)
                throw new InvalidOperationException("Windows audio faylini ijro eta olmadi.");
#else
            throw new FeatureNotSupportedException("Bu qurilmada ilova ichidagi audio ijrosi sozlanmagan.");
#endif
        }

#if WINDOWS
        [System.Runtime.InteropServices.DllImport("winmm.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern bool PlaySound(string fileName, IntPtr module, uint flags);
#endif

        private void OnTasksTabClicked(object? sender, EventArgs e) => ShowPanel(TasksPanel);
        private void OnMonitorTabClicked(object? sender, EventArgs e) => ShowPanel(MonitorPanel);
        private void OnCreateTabClicked(object? sender, EventArgs e) => ShowPanel(CreatePanel);
        private void OnCalendarClicked(object? sender, EventArgs e) => ShowEmployeeSection("Calendar");
        private void OnAllTasksClicked(object? sender, EventArgs e) => ShowEmployeeSection("All");
        private void OnInProgressClicked(object? sender, EventArgs e) => ShowEmployeeSection("InProgress");
        private void OnReturnedClicked(object? sender, EventArgs e) => ShowEmployeeSection("Returned");
        private void OnAcceptedClicked(object? sender, EventArgs e) => ShowEmployeeSection("Accepted");
        private void OnProfileClicked(object? sender, EventArgs e) => ShowEmployeeSection("Profile");
        private void OnBackToTasksClicked(object? sender, EventArgs e) => ShowEmployeeSection("All");

        private void OnEmployeeWorkspaceSizeChanged(object? sender, EventArgs e)
        {
            if (EmployeeWorkspace.Width <= 0)
                return;

            var narrow = EmployeeWorkspace.Width < 500;
            EmployeeWorkspace.ColumnDefinitions = narrow
                ? new ColumnDefinitionCollection { new(GridLength.Star) }
                : new ColumnDefinitionCollection { new(new GridLength(125)), new(GridLength.Star) };
            EmployeeWorkspace.RowDefinitions = narrow
                ? new RowDefinitionCollection { new(GridLength.Auto), new(GridLength.Auto) }
                : new RowDefinitionCollection { new(GridLength.Auto) };
            Grid.SetRow(EmployeeContentPanel, narrow ? 1 : 0);
            Grid.SetColumn(EmployeeContentPanel, narrow ? 0 : 1);
        }

        private void OnManageEmployeesClicked(object? sender, EventArgs e)
        {
            EmployeeManagementPanel.IsVisible = !EmployeeManagementPanel.IsVisible;
        }

        private void OnCalendarDateChanged(object? sender, DateChangedEventArgs e) => RenderCalendarTasks(e.NewDate ?? DateTime.Today);

        private void RenderCalendarTasks(DateTime date)
        {
            if (_currentUser?.Role != AccountRole.Employee)
                return;
            CalendarTasksList.Children.Clear();
            var dueTasks = _tasks.Where(task => task.Assignees.Contains(_currentUser.Name) && task.DueAt.Date == date.Date).OrderBy(task => task.DueAt).ToList();
            if (dueTasks.Count == 0)
                CalendarTasksList.Children.Add(EmptyLabel($"{date:dd.MM.yyyy} kuni topshirilishi kerak bo'lgan topshiriq yo'q."));
            else
                foreach (var task in dueTasks)
                    CalendarTasksList.Children.Add(CreateTaskCard(task));
        }

        private void ShowEmployeeSection(string section)
        {
            if (_currentUser?.Role != AccountRole.Employee)
                return;
            _employeeSection = section;
            CalendarPanel.IsVisible = section == "Calendar";
            ProfilePanel.IsVisible = section == "Profile";
            EmployeeTasksPanel.IsVisible = section is "All" or "InProgress" or "Returned" or "Accepted";
            EmployeeSectionTitle.Text = section switch
            {
                "InProgress" => "Jarayondagi topshiriqlar",
                "Returned" => "Tuzatish uchun qaytarilgan",
                "Accepted" => "Qabul qilingan topshiriqlar",
                _ => "Barcha topshiriqlar"
            };
            EmployeeTasksList.Children.Clear();
            var tasks = _tasks.Where(task => task.Assignees.Contains(_currentUser.Name)).OrderBy(task => task.DueAt);
            tasks = section switch
            {
                "InProgress" => tasks.Where(task => FindSubmission(task, _currentUser.Name) is null || FindSubmission(task, _currentUser.Name)?.Status == SubmissionStatus.Pending).OrderBy(task => task.DueAt),
                "Returned" => tasks.Where(task => FindSubmission(task, _currentUser.Name)?.Status == SubmissionStatus.Returned).OrderBy(task => task.DueAt),
                "Accepted" => tasks.Where(task => FindSubmission(task, _currentUser.Name)?.Status == SubmissionStatus.Accepted).OrderBy(task => task.DueAt),
                _ => tasks
            };
            var visibleTasks = tasks.ToList();
            if (visibleTasks.Count == 0)
                EmployeeTasksList.Children.Add(EmptyLabel("Bu bo'limda hozircha topshiriq yo'q."));
            foreach (var task in visibleTasks)
                EmployeeTasksList.Children.Add(CreateTaskCard(task));

            if (section == "Profile")
                LoadProfileFields();
            SetWorkerNavigationState(section);
        }

        private void SetWorkerNavigationState(string section)
        {
            SetNavigationButton(CalendarNavButton, section == "Calendar");
            SetNavigationButton(AllTasksNavButton, section == "All");
            SetNavigationButton(InProgressNavButton, section == "InProgress");
            SetNavigationButton(ReturnedNavButton, section == "Returned");
            SetNavigationButton(AcceptedNavButton, section == "Accepted");
            SetNavigationButton(ProfileNavButton, section == "Profile");
        }

        private static void SetNavigationButton(Button button, bool selected)
        {
            button.BackgroundColor = selected ? Color.FromArgb("#087E8B") : Color.FromArgb("#E8EDF3");
            button.TextColor = selected ? Colors.White : Color.FromArgb("#344054");
        }

        private void LoadProfileFields()
        {
            if (_currentUser is null)
                return;
            ProfileNameEntry.Text = _currentUser.Name;
            ProfilePhoneEntry.Text = _currentUser.Phone;
            ProfileMfyEntry.Text = _currentUser.Mfy;
            ProfileTelegramEntry.Text = string.IsNullOrWhiteSpace(_currentUser.TelegramUsername) ? "Ko'rsatilmagan" : _currentUser.TelegramUsername;
            ProfileNewPasswordEntry.Text = string.Empty;
            var savedMode = Preferences.Get(ReminderModeKeyPrefix + _currentUser.Phone, ReminderModes[0]);
            var savedTone = Preferences.Get(ReminderToneKeyPrefix + _currentUser.Phone, ReminderTones[1]);
            ReminderModePicker.SelectedIndex = Math.Max(0, Array.IndexOf(ReminderModes, savedMode));
            ReminderTonePicker.SelectedIndex = Math.Max(0, Array.IndexOf(ReminderTones, savedTone));
        }

        private async void OnSaveProfileClicked(object? sender, EventArgs e)
        {
            if (_currentUser is null)
                return;
            var name = ProfileNameEntry.Text?.Trim() ?? string.Empty;
            var password = ProfileNewPasswordEntry.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                await DisplayAlertAsync("Ism bo'sh", "F.I.Sh. bo'sh bo'lishi mumkin emas.", "Tushunarli");
                return;
            }
            if (!string.IsNullOrEmpty(password) && password.Length < 8)
            {
                await DisplayAlertAsync("Parol qisqa", "Yangi parol kamida 8 belgidan iborat bo'lishi kerak.", "Tushunarli");
                return;
            }
            if (_accounts.Any(account => account != _currentUser && account.Name == name))
            {
                await DisplayAlertAsync("Ism band", "Bu ism bilan boshqa profil mavjud. Boshqa ism kiriting.", "Yopish");
                return;
            }

            if (!RenameEmployee(_currentUser.Name, name))
                return;
            _currentUser.Name = name;
            if (!string.IsNullOrEmpty(password))
                SetPassword(_currentUser, password);
            SaveAccounts();
            SaveTasks();
            ShowScreen();
            ShowEmployeeSection("Profile");
            await DisplayAlertAsync("Profil saqlandi", "Ismingiz va tanlagan parolingiz yangilandi.", "Yaxshi");
        }

        private static void SetPassword(UserAccount account, string password)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            account.PasswordSalt = Convert.ToBase64String(salt);
            account.PasswordHash = HashPassword(password, salt);
        }

        private void ShowPanel(View panel)
        {
            TasksPanel.IsVisible = panel == TasksPanel;
            MonitorPanel.IsVisible = panel == MonitorPanel;
            CreatePanel.IsVisible = panel == CreatePanel;
            TasksTabButton.BackgroundColor = panel == TasksPanel ? Color.FromArgb("#087E8B") : Color.FromArgb("#E8EDF3");
            TasksTabButton.TextColor = panel == TasksPanel ? Colors.White : Color.FromArgb("#344054");
            MonitorTabButton.BackgroundColor = panel == MonitorPanel ? Color.FromArgb("#087E8B") : Color.FromArgb("#E8EDF3");
            MonitorTabButton.TextColor = panel == MonitorPanel ? Colors.White : Color.FromArgb("#344054");
            CreateTabButton.BackgroundColor = panel == CreatePanel ? Color.FromArgb("#087E8B") : Color.FromArgb("#E8EDF3");
            CreateTabButton.TextColor = panel == CreatePanel ? Colors.White : Color.FromArgb("#344054");
        }

        private void OnToggleAllAssigneesClicked(object? sender, EventArgs e)
        {
            var selectAll = _assigneeChecks.Any(item => !item.CheckBox.IsChecked);
            foreach (var item in _assigneeChecks)
                item.CheckBox.IsChecked = selectAll;
        }

        private async void OnCreateTaskClicked(object? sender, EventArgs e)
        {
            var title = TitleEntry.Text?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                await DisplayAlertAsync("Topshiriq nomi kerak", "Topshiriq nima haqida ekanini qisqa va aniq yozing.", "Tushunarli");
                return;
            }

            if (_currentUser?.Role != AccountRole.Admin)
                return;

            var assignees = _assigneeChecks.Where(item => item.CheckBox.IsChecked).Select(item => item.Name).ToList();
            if (assignees.Count == 0)
            {
                await DisplayAlertAsync("Xodim tanlanmagan", "Topshiriqni biriktirish uchun kamida bitta xodimni belgilang.", "Tushunarli");
                return;
            }

            if (ExtensionPicker.SelectedItem is not string extension)
            {
                await DisplayAlertAsync("Fayl formatini tanlang", "Xodim qanday fayl topshirishi kerakligini belgilang.", "Tushunarli");
                return;
            }

            var dueAt = (DueDatePicker.Date ?? DateTime.Today).Date + (DueTimePicker.Time ?? TimeSpan.Zero);
            if (dueAt <= DateTime.Now)
            {
                await DisplayAlertAsync("Muddatni tekshiring", "Topshirish sanasi va vaqti kelajakda bo'lishi kerak.", "Tushunarli");
                return;
            }

            var description = DescriptionEditor.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(description))
            {
                var addDescription = await DisplayAlertAsync("Tafsilotlar kiritilmadi", "Xodim vazifani tushunishi uchun bajariladigan ish va kutilgan natijani yozishni tavsiya qilamiz. Baribir davom etasizmi?", "Davom etish", "Tahrirlash");
                if (!addDescription)
                    return;
            }

            var selectedEmployees = _accounts.Where(account => assignees.Contains(account.Name) && account.Role == AccountRole.Employee).ToList();
            if (selectedEmployees.Count != assignees.Count || selectedEmployees.Any(employee => employee.Id == Guid.Empty))
            {
                await DisplayAlertAsync("Xodimlarni yangilang", "Tanlangan xodimlarning server ID raqami topilmadi. Ilovani qayta ochib, ro'yxatni sinxronlang.", "Yopish");
                return;
            }
            var newTask = new WorkTask
            {
                Title = title,
                Description = description,
                Assignees = assignees,
                AssigneeIds = selectedEmployees.ToDictionary(employee => employee.Name, employee => employee.Id),
                DueAt = dueAt,
                RequiredExtension = extension == "Barcha fayllar" ? "*" : extension,
                ReminderIntervalMinutes = OverdueReminderMinutes,
                ExcelTemplatePath = _excelTemplatePath,
                ExcelTemplateName = _excelTemplateName,
                ReminderStates = assignees.Select(employee => new EmployeeReminderState { Employee = employee }).ToList()
            };
            try
            {
                await _api.CreateTaskAsync(new ApiTaskWrite(
                    Guid.Parse(newTask.Id), newTask.Title, newTask.Description,
                    new DateTimeOffset(newTask.DueAt).ToUniversalTime(), newTask.RequiredExtension,
                    selectedEmployees.Select(employee => employee.Id).ToArray(), 0));
                await LoadCloudDataAsync(_currentUser);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
            {
                await DisplayAlertAsync("Topshiriq serverga yuborilmadi", exception.Message, "Yopish");
                return;
            }
            foreach (var employee in _accounts.Where(account => assignees.Contains(account.Name)))
                employee.AllTasksThanked = false;
            SaveAccounts();
            SaveTasks();
            TitleEntry.Text = string.Empty;
            DescriptionEditor.Text = string.Empty;
            _excelTemplatePath = null;
            _excelTemplateName = null;
            ExcelTemplateLabel.Text = "Shablon biriktirilmagan";
            foreach (var item in _assigneeChecks)
                item.CheckBox.IsChecked = false;
            RefreshLists();
            ShowPanel(MonitorPanel);
            await DisplayAlertAsync("Topshiriq yuborildi", $"{string.Join(", ", assignees)} xodimiga topshiriq berildi. Muddat: {dueAt:dd.MM.yyyy HH:mm}.", "Yaxshi");
        }

        private async Task SubmitFileAsync(WorkTask task, CaptureKind captureKind)
        {
            try
            {
                FileResult? file;
                if (captureKind == CaptureKind.Photo)
                {
                    if (!await RequestCameraPermissionAsync(includeMicrophone: false))
                        return;
                    file = await MediaPicker.Default.CapturePhotoAsync();
                }
                else if (captureKind == CaptureKind.Video)
                {
                    if (!await RequestCameraPermissionAsync(includeMicrophone: true))
                        return;
                    file = await MediaPicker.Default.CaptureVideoAsync();
                }
                else
                {
                    file = await FilePicker.Default.PickAsync();
                }

                if (file is null)
                    return;

                var extension = Path.GetExtension(file.FileName);
                if (task.RequiredExtension != "*" && !string.Equals(extension, task.RequiredExtension, StringComparison.OrdinalIgnoreCase))
                {
                    await DisplayAlertAsync("Fayl formati mos emas", $"Bu topshiriq uchun {task.RequiredExtension} fayli kerak. Tanlangan: {extension}.", "Boshqa fayl tanlash");
                    return;
                }

                var safeName = Path.GetFileName(file.FileName);
                var destination = Path.Combine(FileSystem.AppDataDirectory, $"{Guid.NewGuid():N}_{safeName}");
                await using (var source = await file.OpenReadAsync())
                await using (var target = File.Create(destination))
                    await source.CopyToAsync(target);

                var submission = FindSubmission(task, _currentUser!.Name);
                if (submission is null)
                {
                    submission = new TaskSubmission { Employee = _currentUser.Name };
                    task.Submissions.Add(submission);
                }
                submission.FileName = safeName;
                submission.FilePath = destination;
                submission.SubmittedAt = DateTime.Now;
                submission.Status = SubmissionStatus.Pending;
                submission.ReviewComment = string.Empty;
                submission.ReviewedAt = null;
                submission.NotificationSeen = false;
                SaveTasks();
                RefreshLists();
                await DisplayAlertAsync("Hisobot yuborildi", "Hisobotingiz admin ko'rib chiqishi uchun yuborildi. Tasdiqlansa 'Qabul qilindi', tuzatish kerak bo'lsa izohi bilan qaytariladi.", "Yopish");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PermissionException or FeatureNotSupportedException or InvalidOperationException)
            {
                await DisplayAlertAsync("Faylni topshirib bo'lmadi", exception.Message, "Yopish");
            }
        }

        private async Task<bool> RequestCameraPermissionAsync(bool includeMicrophone)
        {
            var camera = await Permissions.CheckStatusAsync<Permissions.Camera>();
            if (camera != PermissionStatus.Granted)
                camera = await Permissions.RequestAsync<Permissions.Camera>();
            if (camera != PermissionStatus.Granted)
            {
                await DisplayAlertAsync("Kamera ruxsati kerak", "Kamera orqali olish uchun ilova sozlamalarida kamera ruxsatini yoqing.", "Tushunarli");
                return false;
            }

            if (includeMicrophone)
            {
                var microphone = await Permissions.CheckStatusAsync<Permissions.Microphone>();
                if (microphone != PermissionStatus.Granted)
                    microphone = await Permissions.RequestAsync<Permissions.Microphone>();
                if (microphone != PermissionStatus.Granted)
                {
                    await DisplayAlertAsync("Mikrofon ruxsati kerak", "Video ovozini yozish uchun mikrofon ruxsatini yoqing.", "Tushunarli");
                    return false;
                }
            }
            return true;
        }

        private async Task CheckRemindersAsync()
        {
            if (!_introCompleted || _reminderCheckRunning || _currentUser?.Role != AccountRole.Employee)
                return;

            _reminderCheckRunning = true;
            try
            {
                var employee = _currentUser;
                var now = DateTime.Now;
                var assignedTasks = _tasks.Where(task => task.Assignees.Contains(employee.Name)).ToList();
                var taskStateChanged = false;
                foreach (var task in assignedTasks)
                {
                    task.ReminderStates ??= [];
                    var state = task.ReminderStates.FirstOrDefault(item => item.Employee == employee.Name);
                    if (state is null)
                    {
                        state = new EmployeeReminderState { Employee = employee.Name };
                        task.ReminderStates.Add(state);
                    }

                    if (!state.AssignmentAnnounced)
                    {
                        await PlayReminderAsync(ReminderClip.NewTask);
                        state.AssignmentAnnounced = true;
                        taskStateChanged = true;
                    }

                    var submission = FindSubmission(task, employee.Name);
                    if (submission is not null && submission.Status != SubmissionStatus.Returned)
                        continue;

                    if (!state.PreDeadlineReminderSent && now >= task.DueAt.AddMinutes(-PreDeadlineReminderMinutes) && now < task.DueAt)
                    {
                        await PlayReminderAsync(ReminderClip.DueSoon);
                        state.PreDeadlineReminderSent = true;
                        taskStateChanged = true;
                    }

                    var nextOverdueReminderAt = state.LastOverdueReminderAt?.AddMinutes(OverdueReminderMinutes) ?? task.DueAt;
                    if (now >= nextOverdueReminderAt)
                    {
                        await PlayReminderAsync(ReminderClip.Overdue);
                        state.LastOverdueReminderAt = now;
                        taskStateChanged = true;
                    }
                }

                if (assignedTasks.Count > 0 && !employee.AllTasksThanked && assignedTasks.All(task => FindSubmission(task, employee.Name)?.Status == SubmissionStatus.Accepted))
                {
                    await PlayReminderAsync(ReminderClip.AllDone);
                    employee.AllTasksThanked = true;
                    SaveAccounts();
                }

                if (taskStateChanged)
                    SaveTasks();
            }
            catch (Exception exception) when (exception is FeatureNotSupportedException or InvalidOperationException or IOException)
            {
                await DisplayAlertAsync("Eslatma ishlamayapti", $"Ovozli eslatma yoki vibratsiyani ishga tushirib bo'lmadi: {exception.Message}", "Yopish");
            }
            finally
            {
                _reminderCheckRunning = false;
            }
        }

        private static class AccountRole
        {
            public const string Admin = "Admin";
            public const string Employee = "Xodim";
        }

        private enum CaptureKind { File, Photo, Video }
        private enum ReminderClip { NewTask, DueSoon, Overdue, AllDone }

        private sealed class UserAccount
        {
            public Guid Id { get; set; } = Guid.NewGuid();
            public string Name { get; set; } = string.Empty;
            public string Phone { get; set; } = string.Empty;
            public string Email { get; set; } = string.Empty;
            public string TelegramUsername { get; set; } = string.Empty;
            public string Mfy { get; set; } = string.Empty;
            public string Role { get; set; } = AccountRole.Employee;
            public string PasswordSalt { get; set; } = string.Empty;
            public string PasswordHash { get; set; } = string.Empty;
            public bool AllTasksThanked { get; set; }
        }

        private sealed class WorkTask
        {
            public string Id { get; set; } = Guid.NewGuid().ToString("N");
            public string Title { get; set; } = string.Empty;
            public string Description { get; set; } = string.Empty;
            public string Assignee { get; set; } = string.Empty;
            public List<string> Assignees { get; set; } = [];
            public Dictionary<string, Guid> AssigneeIds { get; set; } = [];
            public DateTime DueAt { get; set; }
            public string RequiredExtension { get; set; } = string.Empty;
            public int ReminderIntervalMinutes { get; set; } = 60;
            public List<EmployeeReminderState> ReminderStates { get; set; } = [];
            public string? ExcelTemplatePath { get; set;}
            public string? ExcelTemplateName { get; set; }
            public List<TaskSubmission> Submissions { get; set; } = [];
            public string? SubmittedFileName { get; set;}
            public string? SubmittedFilePath { get; set; }
            public DateTime? SubmittedAt { get; set; }
        }

        private sealed class EmployeeReminderState
        {
            public string Employee { get; set; } = string.Empty;
            public bool AssignmentAnnounced { get; set; }
            public bool PreDeadlineReminderSent { get; set; }
            public DateTime? LastOverdueReminderAt { get; set; }
        }

        private sealed class TaskSubmission
        {
            public string Employee { get; set; } = string.Empty;
            public string FileName { get; set; } = string.Empty;
            public string FilePath { get; set; } = string.Empty;
            public DateTime SubmittedAt { get; set; }
            public string Status { get; set; } = SubmissionStatus.Pending;
            public string ReviewComment { get; set; } = string.Empty;
            public DateTime? ReviewedAt { get; set; }
            public bool NotificationSeen { get; set; }
        }

        private static class SubmissionStatus
        {
            public const string Pending = "Pending";
            public const string Accepted = "Accepted";
            public const string Returned = "Returned";
        }
    }
}
