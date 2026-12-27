using Microsoft.Win32;
using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;

namespace ProxiFyreUI.Infrastructure
{
    /// <summary>
    /// The appearance the user asked for. System follows the Windows light/dark apps setting;
    /// Light and Dark force a palette.
    /// </summary>
    public enum UiThemeMode
    {
        System = 0,
        Light = 1,
        Dark = 2
    }

    /// <summary>
    /// A resolved light or dark palette plus the logic that paints WinForms controls with it.
    /// The light palette is the stock WinForms appearance, so applying it restores the default
    /// look after a dark session.
    /// </summary>
    public sealed class UiTheme
    {
        private static UiTheme _current;

        /// <summary>
        /// The palette the running UI uses. MainForm resolves it once from its settings at
        /// startup and it then stays fixed until the next start, so the themed controls, the
        /// colors already applied to the control tree, and the short-lived child dialogs (rule
        /// editor, process picker, input dialogs, message boxes) can never disagree, even when
        /// Windows switches between light and dark while the GUI is open. Until MainForm sets
        /// it (e.g. a message box shown before the main window exists) it follows the Windows
        /// setting, read once.
        /// </summary>
        public static UiTheme Current
        {
            get { return _current ?? (_current = Resolve(UiThemeMode.System)); }
            set { _current = value ?? throw new ArgumentNullException(nameof(value)); }
        }

        public static UiTheme Light { get; } = new UiTheme(false);

        public static UiTheme Dark { get; } = new UiTheme(true);

        public bool IsDark { get; }

        /// <summary>Form, tab page, panel, and group box background.</summary>
        public Color Background { get; }

        /// <summary>Text box, list box, combo box, and grid background.</summary>
        public Color Surface { get; }

        public Color Text { get; }

        public Color SubtleText { get; }

        public Color ButtonBackground { get; }

        public Color GridLine { get; }

        /// <summary>Border color for buttons, group boxes, tabs, and the window frame in dark mode.</summary>
        public Color BorderColor { get; }

        /// <summary>System accent color (or fallback blue) used for focus rings, active tabs, and progress bars.</summary>
        public Color Accent { get; }

        public Color Selection { get; }

        public Color SelectionText { get; }

        public Color Success { get; }

        public Color Error { get; }

        public Color Warning { get; }

        /// <summary>Background for grid rows that carry validation warnings.</summary>
        public Color WarningBackground { get; }

        // Shared renderer that draws tool strips and context menus with the dark palette. Only
        // used in dark mode; light mode resets strips to the default (system) renderer.
        private ToolStripProfessionalRenderer _toolStripRenderer;

        // Owner-draw handlers for controls whose chrome is drawn by the OS (tab headers, group
        // box borders) and can't be recolored with a plain BackColor. Kept per theme so the
        // closures capture the right palette.
        private DrawItemEventHandler _tabDrawHandler;
        private PaintEventHandler _buttonPaintHandler;
        private PaintEventHandler _checkBoxPaintHandler;
        private DrawItemEventHandler _comboBoxDrawItemHandler;

        // Hooked to each control's HandleCreated so the OS dark-scrollbar attribute is applied
        // even when the native handle is created after ApplyTo runs (e.g. from the constructor).
        private static readonly EventHandler DarkScrollbarHandler = OnControlHandleCreatedInDarkMode;

        // Protected in Control, and the grids are stock DataGridViews.
        private static readonly PropertyInfo DoubleBufferedProperty = typeof(Control).GetProperty(
            "DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static readonly Color DefaultAccent = Color.FromArgb(0x00, 0x78, 0xD4);

        private UiTheme(bool isDark)
        {
            IsDark = isDark;
            if (isDark)
            {
                Background = Color.FromArgb(0x20, 0x20, 0x20);       // #202020 neutral Windows 11 background
                Surface = Color.FromArgb(0x2B, 0x2B, 0x2B);          // #2B2B2B neutral table and input surface
                Text = Color.FromArgb(0xF3, 0xF3, 0xF3);             // #F3F3F3 primary text
                SubtleText = Color.FromArgb(0x9E, 0x9E, 0x9E);       // #9E9E9E secondary/disabled text
                ButtonBackground = Color.FromArgb(0x38, 0x38, 0x38); // #383838 neutral button and tab surface
                GridLine = Color.FromArgb(0x45, 0x45, 0x45);         // #454545 neutral gridlines
                BorderColor = Color.FromArgb(0x45, 0x45, 0x45);      // #454545 neutral borders
                Accent = GetSystemAccentColor();
                Selection = BlendOverDarkSurface(Accent, Surface, 0.52);
                SelectionText = Color.White;
                Success = Color.FromArgb(120, 200, 120);
                Error = Color.FromArgb(230, 120, 120);
                Warning = Color.FromArgb(220, 180, 90);
                WarningBackground = Color.FromArgb(70, 62, 38);
            }
            else
            {
                Background = SystemColors.Control;
                Surface = SystemColors.Window;
                Text = SystemColors.ControlText;
                SubtleText = SystemColors.GrayText;
                ButtonBackground = SystemColors.Control;
                GridLine = SystemColors.ControlDark;
                BorderColor = SystemColors.ControlDark;
                Accent = SystemColors.Highlight;
                Selection = SystemColors.Highlight;
                SelectionText = SystemColors.HighlightText;
                Success = Color.DarkGreen;
                Error = Color.DarkRed;
                Warning = Color.DarkGoldenrod;
                WarningBackground = Color.FromArgb(255, 249, 222);
            }
        }

        internal static Color BlendOverDarkSurface(Color accent, Color surface, double alpha)
        {
            int r = (int)Math.Round(surface.R * (1.0 - alpha) + accent.R * alpha);
            int g = (int)Math.Round(surface.G * (1.0 - alpha) + accent.G * alpha);
            int b = (int)Math.Round(surface.B * (1.0 - alpha) + accent.B * alpha);
            return Color.FromArgb(
                Math.Max(0, Math.Min(255, r)),
                Math.Max(0, Math.Min(255, g)),
                Math.Max(0, Math.Min(255, b)));
        }

        private const string AccentKeyPath =
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
        private const string DwmKeyPath =
            @"Software\Microsoft\Windows\DWM";

        public static Color GetSystemAccentColor()
        {
            try
            {
                var sid = GetOtherDesktopUserSid();
                if (sid != null)
                {
                    using (var hive = Registry.Users.OpenSubKey(sid))
                    {
                        if (hive != null)
                            return ReadSystemAccentColor(hive);
                    }
                }
            }
            catch
            {
                // Fall back to the process account below.
            }

            try
            {
                return ReadSystemAccentColor(Registry.CurrentUser);
            }
            catch
            {
                return DefaultAccent;
            }
        }

        internal static Color ReadSystemAccentColor(RegistryKey rootHive)
        {
            if (rootHive == null)
                return DefaultAccent;

            using (var accentKey = rootHive.OpenSubKey(AccentKeyPath))
            {
                if (accentKey != null)
                {
                    if (accentKey.GetValue("AccentPalette") is byte[] palette && palette.Length >= 16)
                    {
                        // Entry 3 (bytes 12..14) is the primary accent RGB in Windows 10/11.
                        return Color.FromArgb(palette[12], palette[13], palette[14]);
                    }

                    if (accentKey.GetValue("AccentColorMenu") is int menuColor)
                        return ColorFromAbgr(menuColor);
                }
            }

            using (var dwmKey = rootHive.OpenSubKey(DwmKeyPath))
            {
                if (dwmKey?.GetValue("AccentColor") is int dwmColor)
                    return ColorFromAbgr(dwmColor);
            }

            return DefaultAccent;
        }

        private static Color ColorFromAbgr(int abgr)
        {
            int r = abgr & 0xFF;
            int g = (abgr >> 8) & 0xFF;
            int b = (abgr >> 16) & 0xFF;
            return Color.FromArgb(r, g, b);
        }

        /// <summary>
        /// Resolves a requested mode to a concrete palette. System reads the current Windows
        /// personalization on every call; callers that paint use <see cref="Current"/>, which
        /// is resolved once, instead of calling this repeatedly.
        /// </summary>
        public static UiTheme Resolve(UiThemeMode mode)
        {
            return Resolve(mode, SystemInformation.HighContrast, GetSystemUsesDarkTheme, GetWindowsBuildNumber());
        }

        /// <summary>
        /// Windows 10 version 1809, the first build on which the window frame and title bar
        /// can be drawn dark (see <see cref="SetImmersiveDarkMode"/>).
        /// </summary>
        internal const int FirstBuildWithDarkWindowFrame = 17763;

        internal static UiTheme Resolve(UiThemeMode mode, bool highContrast, Func<bool> systemUsesDarkTheme,
            int windowsBuildNumber)
        {
            switch (mode)
            {
                case UiThemeMode.Dark:
                    return Dark;
                case UiThemeMode.Light:
                    return Light;
                default:
                    return !highContrast &&
                           windowsBuildNumber >= FirstBuildWithDarkWindowFrame &&
                           systemUsesDarkTheme()
                        ? Dark
                        : Light;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OsVersionInfo
        {
            public int Size;
            public int MajorVersion;
            public int MinorVersion;
            public int BuildNumber;
            public int PlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string ServicePack;
        }

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref OsVersionInfo versionInfo);

        internal static int GetWindowsBuildNumber()
        {
            try
            {
                var info = new OsVersionInfo { Size = Marshal.SizeOf(typeof(OsVersionInfo)) };
                return RtlGetVersion(ref info) == 0 ? info.BuildNumber : 0;
            }
            catch (EntryPointNotFoundException)
            {
                return 0;
            }
            catch (DllNotFoundException)
            {
                return 0;
            }
        }

        private const string PersonalizeKeyPath =
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        private const int WtsCurrentSession = -1;
        internal const int WtsUserName = 5;
        internal const int WtsDomainName = 7;

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WTSQuerySessionInformation(
            IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytesReturned);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr memory);

        public static bool GetSystemUsesDarkTheme()
        {
            try
            {
                var sid = GetOtherDesktopUserSid();
                if (sid != null)
                {
                    using (var hive = Registry.Users.OpenSubKey(sid))
                    {
                        if (hive != null)
                        {
                            using (var key = hive.OpenSubKey(PersonalizeKeyPath))
                                return ReadUsesDarkTheme(key);
                        }
                    }
                }
            }
            catch
            {
                // Fall back to the process account below.
            }

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath))
                    return ReadUsesDarkTheme(key);
            }
            catch
            {
                return false;
            }
        }

        internal static bool ReadUsesDarkTheme(RegistryKey personalizeKey)
        {
            var value = personalizeKey?.GetValue("AppsUseLightTheme");
            return value is int intValue && intValue == 0;
        }

        private static string GetOtherDesktopUserSid()
        {
            var user = QuerySessionString(WtsUserName);
            if (string.IsNullOrEmpty(user))
                return null;
            var domain = QuerySessionString(WtsDomainName) ?? string.Empty;
            if (string.Equals(user, Environment.UserName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(domain, Environment.UserDomainName, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return FindUserHive(Registry.Users, user, domain);
        }

        internal static string FindUserHive(RegistryKey users, string user, string domain)
        {
            string byName = null;
            var byNameCount = 0;
            foreach (var hive in users.GetSubKeyNames())
            {
                try
                {
                    using (var environment = users.OpenSubKey(hive + @"\Volatile Environment"))
                    {
                        if (!string.Equals(environment?.GetValue("USERNAME") as string, user,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (string.Equals(environment.GetValue("USERDOMAIN") as string ?? string.Empty,
                                domain ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                        {
                            return hive;
                        }

                        byName = hive;
                        byNameCount++;
                    }
                }
                catch (SecurityException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return byNameCount == 1 ? byName : null;
        }

        internal static string QuerySessionString(int infoClass)
        {
            if (!WTSQuerySessionInformation(IntPtr.Zero, WtsCurrentSession, infoClass, out var buffer, out _))
                return null;
            try
            {
                return Marshal.PtrToStringUni(buffer);
            }
            finally
            {
                WTSFreeMemory(buffer);
            }
        }

        public void ApplyTo(Control root)
        {
            if (root == null)
                return;

            ApplyToControlRecursive(root);
        }

        public void ApplyToToolStrip(ToolStrip strip)
        {
            if (strip == null)
                return;

            ThemeToolStrip(strip);
        }

        private const int DwmWindowCornerPreference = 33;
        private const int DwmWcpRound = 2;

        public void ApplyToForm(Form form)
        {
            if (form == null || !form.IsHandleCreated)
                return;

            SetImmersiveDarkMode(form.Handle, IsDark);
            if (GetWindowsBuildNumber() >= 22000)
            {
                int cornerPreference = DwmWcpRound;
                DwmSetWindowAttribute(form.Handle, DwmWindowCornerPreference, ref cornerPreference, sizeof(int));
            }
        }

        internal void PrepareForm(Form form)
        {
            ApplyToForm(form);
            form.HandleCreated -= DarkFormHandleHandler;
            form.Shown -= DarkFormShownHandler;
            if (IsDark)
            {
                form.HandleCreated += DarkFormHandleHandler;
                form.Shown += DarkFormShownHandler;
            }
        }

        private static readonly EventHandler DarkFormHandleHandler = OnFormHandleCreatedInDarkMode;
        private static readonly EventHandler DarkFormShownHandler = OnFormShownInDarkMode;

        private static void OnFormHandleCreatedInDarkMode(object sender, EventArgs e)
        {
            var form = (Form)sender;
            Dark.ApplyToForm(form);
            if (form.TopLevel && !form.RecreatingHandle)
                SetCloak(form.Handle, true);
        }

        private static void OnFormShownInDarkMode(object sender, EventArgs e)
        {
            PaintAndUncloak((Form)sender);
        }

        internal void ShowAgain(Form form, Action show)
        {
            if (!IsDark || form.Visible || !form.IsHandleCreated)
            {
                show();
                return;
            }

            SetCloak(form.Handle, true);
            try
            {
                show();
            }
            finally
            {
                PaintAndUncloak(form);
            }
        }

        private static void PaintAndUncloak(Form form)
        {
            if (!form.IsHandleCreated)
                return;

            var handle = form.Handle;
            try
            {
                RedrawWindow(handle, IntPtr.Zero, IntPtr.Zero,
                    RdwInvalidate | RdwErase | RdwAllChildren | RdwUpdateNow);
            }
            finally
            {
                SetCloak(handle, false);
            }
        }

        internal static void UncloakOpenForms()
        {
            foreach (Form form in Application.OpenForms)
            {
                if (form.IsHandleCreated)
                    SetCloak(form.Handle, false);
            }
        }

        internal static bool SetCloak(IntPtr handle, bool cloak)
        {
            int value = cloak ? 1 : 0;
            return DwmSetWindowAttribute(handle, DwmCloak, ref value, sizeof(int)) == 0;
        }

        internal static void SetImmersiveDarkMode(IntPtr handle, bool dark)
        {
            if (handle == IntPtr.Zero)
                return;

            int value = dark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, DwmUseImmersiveDarkModeBefore2004, ref value, sizeof(int));
        }

        private void ApplyDarkScrollbars(Control control)
        {
            if (control.IsHandleCreated)
                ApplyDarkScrollbarsToHandle(control.Handle);
            control.HandleCreated -= DarkScrollbarHandler;
            if (IsDark)
                control.HandleCreated += DarkScrollbarHandler;
        }

        private static void OnControlHandleCreatedInDarkMode(object sender, EventArgs e)
        {
            if (sender is Control control)
                Dark.ApplyDarkScrollbarsToHandle(control.Handle);
        }

        private void ApplyDarkScrollbarsToHandle(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
                return;

            SetImmersiveDarkMode(handle, IsDark);
            if (IsDark)
                SetWindowTheme(handle, "DarkMode_Explorer", null);
        }

        private DrawItemEventHandler TabDrawHandler
        {
            get
            {
                if (_tabDrawHandler == null)
                    _tabDrawHandler = OnTabDrawItem;
                return _tabDrawHandler;
            }
        }

        private PaintEventHandler ButtonPaintHandler
        {
            get
            {
                if (_buttonPaintHandler == null)
                    _buttonPaintHandler = OnButtonPaint;
                return _buttonPaintHandler;
            }
        }

        private PaintEventHandler CheckBoxPaintHandler
        {
            get
            {
                if (_checkBoxPaintHandler == null)
                    _checkBoxPaintHandler = OnCheckBoxPaint;
                return _checkBoxPaintHandler;
            }
        }

        private DrawItemEventHandler ComboBoxDrawItemHandler
        {
            get
            {
                if (_comboBoxDrawItemHandler == null)
                    _comboBoxDrawItemHandler = OnComboBoxDrawItem;
                return _comboBoxDrawItemHandler;
            }
        }

        private void OnTabDrawItem(object sender, DrawItemEventArgs e)
        {
            var tabControl = (TabControl)sender;
            if (e.Index < 0 || e.Index >= tabControl.TabPages.Count)
                return;

            var rect = tabControl.GetTabRect(e.Index);
            var selected = e.Index == tabControl.SelectedIndex;
            using (var background = new SolidBrush(ButtonBackground))
                e.Graphics.FillRectangle(background, rect);
            using (var border = new Pen(BorderColor))
                e.Graphics.DrawRectangle(border, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);

            if (selected)
            {
                using (var accent = new Pen(Accent, 2))
                    e.Graphics.DrawLine(accent, rect.X, rect.Bottom - 2, rect.Right - 1, rect.Bottom - 2);
            }

            var page = tabControl.TabPages[e.Index];
            using (var textBrush = new SolidBrush(selected ? Text : SubtleText))
            {
                var size = e.Graphics.MeasureString(page.Text, tabControl.Font);
                var x = rect.X + (rect.Width - size.Width) / 2f;
                var y = rect.Y + (rect.Height - size.Height) / 2f;
                e.Graphics.DrawString(page.Text, tabControl.Font, textBrush, x, y);
            }
        }

        private void OnButtonPaint(object sender, PaintEventArgs e)
        {
            var button = (Button)sender;
            var rect = button.ClientRectangle;
            if (rect.Width <= 1 || rect.Height <= 1)
                return;

            var g = e.Graphics;
            var parentBg = button.Parent != null ? button.Parent.BackColor : Background;
            if (parentBg == Color.Empty || parentBg == Color.Transparent)
                parentBg = Background;
            using (var clearBrush = new SolidBrush(parentBg))
                g.FillRectangle(clearBrush, rect);

            float scale = Win11Graphics.GetScale(button.DeviceDpi);
            float radius = 4f * scale;

            bool isPressed = button.Enabled && (Control.MouseButtons & MouseButtons.Left) != 0 &&
                             button.ClientRectangle.Contains(button.PointToClient(Control.MousePosition));
            bool isHovered = button.Enabled && !isPressed &&
                             button.ClientRectangle.Contains(button.PointToClient(Control.MousePosition));

            Color fillColor;
            Color borderColor;
            Color textColor;

            if (!button.Enabled)
            {
                fillColor = Color.FromArgb(0x26, 0x26, 0x26);
                borderColor = Color.FromArgb(0x36, 0x36, 0x36);
                textColor = SubtleText;
            }
            else if (isPressed)
            {
                fillColor = Color.FromArgb(0x2C, 0x2C, 0x2C);
                borderColor = BorderColor;
                textColor = SubtleText;
            }
            else if (isHovered)
            {
                fillColor = Color.FromArgb(0x42, 0x42, 0x42);
                borderColor = Color.FromArgb(0x55, 0x55, 0x55);
                textColor = Text;
            }
            else
            {
                fillColor = ButtonBackground;
                borderColor = button.Focused ? Accent : BorderColor;
                textColor = Text;
            }

            Win11Graphics.FillAndDrawRoundedRect(g, rect, radius, fillColor, borderColor);

            if (button.Enabled && !isPressed && rect.Width > 8)
            {
                int inset = Math.Max(3, (int)Math.Round(3f * scale));
                using (var topHighlight = new Pen(Color.FromArgb(30, 255, 255, 255), 1f))
                    g.DrawLine(topHighlight, inset, 1, rect.Width - inset - 1, 1);
            }

            TextRenderer.DrawText(g, button.Text, button.Font, rect, textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private void OnCheckBoxPaint(object sender, PaintEventArgs e)
        {
            var checkBox = (CheckBox)sender;
            float scale = Win11Graphics.GetScale(checkBox.DeviceDpi);
            var glyphSize = Math.Max(13, checkBox.Font.Height - 4);
            var glyphRect = new Rectangle(0, (checkBox.ClientSize.Height - glyphSize) / 2, glyphSize, glyphSize);

            var fillColor = checkBox.Checked ? Accent : Surface;
            var borderColor = checkBox.Checked ? Accent : BorderColor;
            Win11Graphics.FillAndDrawRoundedRect(e.Graphics, glyphRect, 3f * scale, fillColor, borderColor);

            if (checkBox.Checked)
            {
                var oldSmoothing = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                try
                {
                    using (var check = new Pen(Color.White, Math.Max(1.5f, 1.8f * scale)))
                    {
                        check.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                        check.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                        check.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                        e.Graphics.DrawLines(check, new[]
                        {
                            new PointF(glyphRect.Left + glyphSize * 0.22f, glyphRect.Top + glyphSize * 0.52f),
                            new PointF(glyphRect.Left + glyphSize * 0.42f, glyphRect.Bottom - glyphSize * 0.25f),
                            new PointF(glyphRect.Right - glyphSize * 0.20f, glyphRect.Top + glyphSize * 0.26f)
                        });
                    }
                }
                finally
                {
                    e.Graphics.SmoothingMode = oldSmoothing;
                }
            }
        }

        private const TextFormatFlags ComboBoxItemFlags =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        private void OnComboBoxDrawItem(object sender, DrawItemEventArgs e)
        {
            var comboBox = (ComboBox)sender;
            if (e.Index < 0 || e.Index >= comboBox.Items.Count)
            {
                using (var background = new SolidBrush(comboBox.Enabled ? Surface : Color.FromArgb(0x24, 0x24, 0x24)))
                    e.Graphics.FillRectangle(background, e.Bounds);
                return;
            }

            var text = comboBox.GetItemText(comboBox.Items[e.Index]);

            if (!comboBox.DroppedDown)
            {
                var enabled = comboBox.Enabled;
                using (var background = new SolidBrush(enabled ? Surface : Color.FromArgb(0x24, 0x24, 0x24)))
                    e.Graphics.FillRectangle(background, e.Bounds);
                TextRenderer.DrawText(e.Graphics, text, comboBox.Font, e.Bounds, enabled ? Text : SubtleText,
                    ComboBoxItemFlags);
                return;
            }

            bool highlighted = (e.State & DrawItemState.Selected) != 0;
            using (var background = new SolidBrush(highlighted ? Selection : Surface))
                e.Graphics.FillRectangle(background, e.Bounds);
            var textColor = highlighted ? SelectionText : Text;
            TextRenderer.DrawText(e.Graphics, text, comboBox.Font, e.Bounds, textColor,
                ComboBoxItemFlags);
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        private const int DwmUseImmersiveDarkMode = 20;
        private const int DwmUseImmersiveDarkModeBefore2004 = 19;
        private const int DwmCloak = 13;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RedrawWindow(IntPtr hwnd, IntPtr updateRect, IntPtr updateRegion, uint flags);

        private const uint RdwInvalidate = 0x0001;
        private const uint RdwErase = 0x0004;
        private const uint RdwAllChildren = 0x0080;
        private const uint RdwUpdateNow = 0x0100;

        private void ApplyToControlRecursive(Control control)
        {
            ApplyToControl(control);
            if (control is DarkTextBox)
                return;
            foreach (Control child in control.Controls)
                ApplyToControlRecursive(child);
        }

        private DataGridViewCellStyle WithHeaderColors(DataGridViewCellStyle style)
        {
            return new DataGridViewCellStyle(style)
            {
                BackColor = Background,
                ForeColor = Text,
                SelectionBackColor = Selection,
                SelectionForeColor = SelectionText
            };
        }

        private void ThemeToolStrip(ToolStrip strip)
        {
            if (IsDark)
            {
                strip.BackColor = Background;
                strip.ForeColor = Text;
                strip.Renderer = ToolStripRenderer;
            }
            else
            {
                strip.BackColor = Color.Empty;
                strip.ForeColor = Color.Empty;
                strip.RenderMode = strip is StatusStrip
                    ? ToolStripRenderMode.System
                    : ToolStripRenderMode.ManagerRenderMode;
            }
        }

        private ToolStripProfessionalRenderer ToolStripRenderer
        {
            get
            {
                if (_toolStripRenderer == null)
                    _toolStripRenderer = new DarkToolStripRenderer(this);
                return _toolStripRenderer;
            }
        }

        private void ForceDarkSurface(Control control)
        {
            var property = control.GetType().GetProperty("UseVisualStyleBackColor");
            if (property != null && property.CanWrite)
                property.SetValue(control, false, null);
            control.BackColor = Background;
        }

        private void ApplyToControl(Control control)
        {
            if (control is DataGridView)
                DoubleBufferedProperty.SetValue(control, true, null);

            if (IsDark)
            {
                ForceDarkSurface(control);
                switch (control)
                {
                    case Form form:
                        form.BackColor = Background;
                        form.ForeColor = Text;
                        PrepareForm(form);
                        break;
                    case DataGridView grid:
                        grid.BackgroundColor = Surface;
                        grid.GridColor = GridLine;
                        grid.BorderStyle = BorderStyle.None;
                        grid.DefaultCellStyle.BackColor = Surface;
                        grid.DefaultCellStyle.ForeColor = Text;
                        grid.DefaultCellStyle.SelectionBackColor = Selection;
                        grid.DefaultCellStyle.SelectionForeColor = SelectionText;
                        grid.EnableHeadersVisualStyles = false;
                        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
                        grid.ColumnHeadersDefaultCellStyle = WithHeaderColors(grid.ColumnHeadersDefaultCellStyle);
                        grid.RowHeadersDefaultCellStyle = WithHeaderColors(grid.RowHeadersDefaultCellStyle);
                        ApplyDarkScrollbars(grid);
                        break;
                    case ComboBox comboBox:
                        comboBox.BackColor = Surface;
                        comboBox.ForeColor = Text;
                        comboBox.DrawMode = DrawMode.OwnerDrawFixed;
                        comboBox.DrawItem -= ComboBoxDrawItemHandler;
                        comboBox.DrawItem += ComboBoxDrawItemHandler;
                        break;
                    case RichTextBox richTextBox:
                        richTextBox.BackColor = Surface;
                        richTextBox.ForeColor = Text;
                        richTextBox.BorderStyle = BorderStyle.None;
                        break;
                    case DarkTextBox darkTextBox:
                        darkTextBox.RefreshThemeColors();
                        break;
                    case TextBox textBox:
                        textBox.BackColor = Surface;
                        textBox.ForeColor = Text;
                        break;
                    case DarkListBox darkListBox:
                        darkListBox.BackColor = Surface;
                        darkListBox.ForeColor = Text;
                        darkListBox.BorderStyle = BorderStyle.FixedSingle;
                        darkListBox.ApplyTheme(this);
                        break;
                    case ListBox listBox:
                        listBox.BackColor = Surface;
                        listBox.ForeColor = Text;
                        listBox.BorderStyle = BorderStyle.None;
                        break;
                    case GroupBox groupBox:
                        groupBox.BackColor = Surface;
                        groupBox.ForeColor = Text;
                        break;
                    case Button button:
                        button.UseVisualStyleBackColor = false;
                        button.FlatStyle = FlatStyle.Flat;
                        button.FlatAppearance.BorderColor = BorderColor;
                        button.FlatAppearance.BorderSize = 1;
                        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(0x42, 0x42, 0x42);
                        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(0x2C, 0x2C, 0x2C);
                        button.BackColor = ButtonBackground;
                        button.ForeColor = Text;
                        button.Paint -= ButtonPaintHandler;
                        button.Paint += ButtonPaintHandler;
                        break;
                    case Label label:
                        label.BackColor = Color.Empty;
                        label.ForeColor = Text;
                        break;
                    case CheckBox checkBox:
                        checkBox.UseVisualStyleBackColor = false;
                        checkBox.BackColor = Color.Empty;
                        checkBox.ForeColor = Text;
                        checkBox.Paint -= CheckBoxPaintHandler;
                        checkBox.Paint += CheckBoxPaintHandler;
                        break;
                    case TabControl tabControl:
                        tabControl.BackColor = Surface;
                        tabControl.DrawMode = TabDrawMode.OwnerDrawFixed;
                        tabControl.DrawItem -= TabDrawHandler;
                        tabControl.DrawItem += TabDrawHandler;
                        (tabControl as DarkTabControl)?.ApplyTheme(true);
                        break;
                    case TabPage tabPage:
                        tabPage.UseVisualStyleBackColor = false;
                        tabPage.BackColor = Surface;
                        tabPage.ForeColor = Text;
                        break;
                    case ToolStrip toolStrip:
                        ThemeToolStrip(toolStrip);
                        break;
                    case DarkBorderPanel borderPanel:
                        borderPanel.ApplyTheme(this);
                        break;
                    case Panel panel:
                        panel.BackColor = Color.Empty;
                        break;
                    case ProgressBar progressBar:
                        progressBar.BackColor = Surface;
                        (progressBar as DarkProgressBar)?.ApplyTheme(this);
                        break;
                    case NumericUpDown numericUpDown:
                        numericUpDown.BackColor = Surface;
                        numericUpDown.ForeColor = Text;
                        break;
                }
            }
            else
            {
                switch (control)
                {
                    case Form form:
                        form.BackColor = Color.Empty;
                        form.ForeColor = Color.Empty;
                        PrepareForm(form);
                        break;
                    case DataGridView grid:
                        grid.BackgroundColor = SystemColors.Window;
                        grid.GridColor = SystemColors.ControlDark;
                        grid.EnableHeadersVisualStyles = true;
                        grid.BorderStyle = BorderStyle.FixedSingle;
                        break;
                    case ComboBox comboBox:
                        comboBox.BackColor = Color.Empty;
                        comboBox.ForeColor = Color.Empty;
                        comboBox.DrawMode = DrawMode.Normal;
                        comboBox.DrawItem -= ComboBoxDrawItemHandler;
                        break;
                    case RichTextBox richTextBox:
                        richTextBox.BackColor = Surface;
                        richTextBox.ForeColor = Color.Empty;
                        richTextBox.BorderStyle = BorderStyle.Fixed3D;
                        break;
                    case DarkTextBox darkTextBox:
                        darkTextBox.RefreshThemeColors();
                        break;
                    case TextBox textBox:
                        textBox.BackColor = Color.Empty;
                        textBox.ForeColor = Color.Empty;
                        break;
                    case DarkListBox darkListBox:
                        darkListBox.BackColor = Color.Empty;
                        darkListBox.ForeColor = Color.Empty;
                        darkListBox.BorderStyle = BorderStyle.Fixed3D;
                        darkListBox.ApplyTheme(this);
                        break;
                    case ListBox listBox:
                        listBox.BackColor = Color.Empty;
                        listBox.ForeColor = Color.Empty;
                        listBox.BorderStyle = BorderStyle.Fixed3D;
                        break;
                    case GroupBox groupBox:
                        groupBox.BackColor = Color.Empty;
                        groupBox.ForeColor = Color.Empty;
                        break;
                    case Button button:
                        button.FlatStyle = FlatStyle.Standard;
                        button.FlatAppearance.BorderColor = Color.Empty;
                        button.FlatAppearance.BorderSize = 0;
                        button.FlatAppearance.MouseOverBackColor = Color.Empty;
                        button.FlatAppearance.MouseDownBackColor = Color.Empty;
                        button.BackColor = Color.Empty;
                        button.ForeColor = Color.Empty;
                        button.UseVisualStyleBackColor = true;
                        button.Paint -= ButtonPaintHandler;
                        break;
                    case Label label:
                        label.ForeColor = Color.Empty;
                        break;
                    case CheckBox checkBox:
                        checkBox.BackColor = Color.Empty;
                        checkBox.ForeColor = Color.Empty;
                        checkBox.UseVisualStyleBackColor = true;
                        checkBox.Paint -= CheckBoxPaintHandler;
                        break;
                    case TabControl tabControl:
                        tabControl.BackColor = Color.Empty;
                        tabControl.DrawMode = TabDrawMode.Normal;
                        tabControl.DrawItem -= TabDrawHandler;
                        (tabControl as DarkTabControl)?.ApplyTheme(false);
                        break;
                    case TabPage tabPage:
                        tabPage.BackColor = Color.Empty;
                        tabPage.ForeColor = Color.Empty;
                        tabPage.UseVisualStyleBackColor = true;
                        break;
                    case ToolStrip toolStrip:
                        ThemeToolStrip(toolStrip);
                        break;
                    case DarkBorderPanel borderPanel:
                        borderPanel.ApplyTheme(this);
                        break;
                    case Panel panel:
                        panel.BackColor = Color.Empty;
                        break;
                    case ProgressBar progressBar:
                        progressBar.BackColor = Color.Empty;
                        (progressBar as DarkProgressBar)?.ApplyTheme(this);
                        break;
                    case NumericUpDown numericUpDown:
                        numericUpDown.BackColor = Color.Empty;
                        numericUpDown.ForeColor = Color.Empty;
                        numericUpDown.BorderStyle = BorderStyle.Fixed3D;
                        break;
                }
            }

            ApplyDarkScrollbars(control);
        }

        private sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
        {
            private readonly UiTheme _theme;

            public DarkToolStripRenderer(UiTheme theme)
                : base(new DarkProfessionalColorTable(theme))
            {
                _theme = theme;
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                if (e.ToolStrip is StatusStrip)
                {
                    using (var pen = new Pen(_theme.BorderColor))
                        e.Graphics.DrawLine(
                            pen,
                            e.AffectedBounds.Left,
                            e.AffectedBounds.Top,
                            e.AffectedBounds.Right - 1,
                            e.AffectedBounds.Top);
                    return;
                }

                base.OnRenderToolStripBorder(e);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (e.Item == null || e.Item.Enabled || e.TextDirection != ToolStripTextDirection.Horizontal)
                {
                    base.OnRenderItemText(e);
                    return;
                }

                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, _theme.SubtleText, e.TextFormat);
            }
        }

        private sealed class DarkProfessionalColorTable : ProfessionalColorTable
        {
            private readonly UiTheme _theme;

            public DarkProfessionalColorTable(UiTheme theme)
            {
                _theme = theme;
            }

            public override Color ToolStripGradientBegin => _theme.Background;
            public override Color ToolStripGradientMiddle => _theme.Background;
            public override Color ToolStripGradientEnd => _theme.Background;
            public override Color ToolStripBorder => _theme.GridLine;
            public override Color ToolStripDropDownBackground => _theme.Background;
            public override Color ImageMarginGradientBegin => _theme.Background;
            public override Color ImageMarginGradientMiddle => _theme.Background;
            public override Color ImageMarginGradientEnd => _theme.Background;
            public override Color MenuBorder => _theme.GridLine;
            public override Color MenuItemSelected => _theme.Selection;
            public override Color MenuItemSelectedGradientBegin => _theme.Selection;
            public override Color MenuItemSelectedGradientEnd => _theme.Selection;
            public override Color MenuItemPressedGradientBegin => _theme.Selection;
            public override Color MenuItemPressedGradientEnd => _theme.Selection;
            public override Color MenuItemBorder => _theme.GridLine;
            public override Color SeparatorDark => _theme.GridLine;
            public override Color SeparatorLight => _theme.GridLine;
        }
    }
}
