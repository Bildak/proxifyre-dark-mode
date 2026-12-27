using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ProxiFyreUI.Infrastructure
{
    /// <summary>
    /// A ComboBox that removes the light-mode drop-down arrow button in dark mode by painting
    /// its own dark arrow over the OS-drawn one. The stock ComboBox draws the arrow box via
    /// Windows visual styles and ignores BackColor, so it must be overpainted. In light mode it
    /// defers to the stock WinForms appearance.
    /// </summary>
    public class DarkComboBox : ComboBox
    {
        private const int WmPaint = 0x000F;

        // The border carries the focus cue in dark mode, so it must be repainted when the
        // focus moves.
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            var theme = UiTheme.Current;
            if (!theme.IsDark || m.Msg != WmPaint)
                return;

            using (var g = Graphics.FromHwnd(Handle))
            {
                // Fill the outer ring with the border color. The native (visual-style) border
                // is 2px (a light outer line plus a white inner highlight) and is drawn even
                // in dark mode, so painting a 2px ring opaquely fully covers it instead of
                // leaving a bright line. The owner-drawn closed box shows no focus rectangle,
                // so the ring takes the accent color while the combo box has the keyboard
                // focus, like the dark text box border.
                using (var borderBrush = new SolidBrush(Focused ? theme.Accent : theme.BorderColor))
                {
                    g.FillRectangle(borderBrush, 0, 0, Width, 2);            // top
                    g.FillRectangle(borderBrush, 0, Height - 2, Width, 2);   // bottom
                    g.FillRectangle(borderBrush, 0, 0, 2, Height);           // left
                    g.FillRectangle(borderBrush, Width - 2, 0, 2, Height);   // right
                }

                // Cover the white arrow button on the right, inside the 2px border ring. The
                // native button's left edge is a bright vertical line (white plus light gray)
                // sitting just left of the button face, so extend the fill 1px past the
                // button on both sides to fully swallow that line without shifting the arrow.
                // The native button is as wide as a scroll bar on this control's monitor,
                // which with per-monitor DPI need not be the system-DPI value.
                int buttonWidth = SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi);
                var arrowRect = new Rectangle(Width - buttonWidth - 3, 2, buttonWidth + 1, Height - 4);
                using (var brush = new SolidBrush(Enabled ? theme.ButtonBackground : Color.FromArgb(0x26, 0x26, 0x26)))
                    g.FillRectangle(brush, arrowRect);

                // Draw a custom chevron arrow, sized for this control's monitor like the
                // button it sits on.
                var arrowScale = DeviceDpi / 96f;
                var halfWidth = (int)Math.Round(4 * arrowScale);
                var center = new Point(arrowRect.Left + arrowRect.Width / 2, arrowRect.Top + arrowRect.Height / 2);
                var arrowPoints = new[]
                {
                    new Point(center.X - halfWidth, center.Y - (int)Math.Round(2 * arrowScale)),
                    new Point(center.X + halfWidth, center.Y - (int)Math.Round(2 * arrowScale)),
                    new Point(center.X, center.Y + (int)Math.Round(3 * arrowScale))
                };
                using (var arrowBrush = new SolidBrush(Enabled ? theme.Text : theme.SubtleText))
                    g.FillPolygon(arrowBrush, arrowPoints);
            }
        }
    }

    /// <summary>
    /// A panel that gives its single docked child (the log view's RichTextBox) a themed 1px
    /// border in dark mode. The native 3D sunken border of a RichTextBox lives in the
    /// non-client area and stays light whatever BackColor is, so in dark mode the theme
    /// switches the box to BorderStyle.None and this panel shows through a 1px padding in the
    /// border color. The box itself is left entirely to the OS, so its client area, scrolling
    /// and scrollbars work as stock. In light mode the panel has no padding and the child
    /// keeps its stock border.
    /// </summary>
    internal static class Win11Graphics
    {
        public static float GetScale(int dpi) => dpi > 0 ? dpi / 96f : 1f;

        public static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            if (radius <= 0.1f || bounds.Width <= 0 || bounds.Height <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }

            float d = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillAndDrawRoundedRect(Graphics g, Rectangle bounds, float radius, Color fillColor, Color borderColor)
        {
            if (bounds.Width <= 1 || bounds.Height <= 1)
                return;

            var oldSmoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                var rectF = new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1f, bounds.Height - 1f);
                using (var path = CreateRoundedRect(rectF, radius))
                {
                    if (fillColor != Color.Empty)
                    {
                        using (var brush = new SolidBrush(fillColor))
                            g.FillPath(brush, path);
                    }
                    if (borderColor != Color.Empty)
                    {
                        using (var pen = new Pen(borderColor, 1f))
                            g.DrawPath(pen, path);
                    }
                }
            }
            finally
            {
                g.SmoothingMode = oldSmoothing;
            }
        }
    }

    public class DarkBorderPanel : Panel
    {
        public DarkBorderPanel()
        {
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }

        public void ApplyTheme(UiTheme theme)
        {
            if (theme == null)
                throw new ArgumentNullException(nameof(theme));

            int pad = theme.IsDark ? Math.Max(2, (int)Math.Round(2 * Win11Graphics.GetScale(DeviceDpi))) : 0;
            Padding = theme.IsDark ? new Padding(pad) : Padding.Empty;
            BackColor = Color.Empty;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var theme = UiTheme.Current;
            if (!theme.IsDark)
                return;

            float radius = 6f * Win11Graphics.GetScale(DeviceDpi);
            Win11Graphics.FillAndDrawRoundedRect(e.Graphics, ClientRectangle, radius, theme.Surface, theme.BorderColor);
        }
    }

    /// <summary>
    /// A text box that draws a crisp, theme-aware border by wrapping a borderless
    /// <see cref="TextBox"/> inside a <see cref="Panel"/>. This completely bypasses
    /// Windows' native border drawing (which stays white in dark mode) and gives full
    /// control over the border color, including a focus accent. In light mode it defers
    /// to the stock WinForms appearance.
    /// </summary>
    public class DarkTextBox : Panel
    {
        // The dark-mode padding between the drawn border and the inner box. Kept so it can be
        // restored (already DPI-scaled, if scaling has happened) after light mode removed it.
        private Padding _darkPadding = new Padding(5, 4, 5, 4);

        private const int EmGetMargins = 0x00D4;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        public TextBox InnerTextBox { get; } = new TextBox();

        /// <summary>
        /// The text as the inner box shows it: masked when the box masks its content. Used
        /// when this panel draws the text itself, so a password is never drawn in clear text.
        /// </summary>
        internal string DisplayText
        {
            get
            {
                var text = InnerTextBox.Text;
                if (InnerTextBox.UseSystemPasswordChar)
                    return new string('\u25CF', text.Length);
                if (InnerTextBox.PasswordChar != '\0')
                    return new string(InnerTextBox.PasswordChar, text.Length);
                return text;
            }
        }

        private bool IsMasked => InnerTextBox.UseSystemPasswordChar || InnerTextBox.PasswordChar != '\0';

        // True while the inner box is hidden and this panel draws the text (disabled, dark).
        private bool _paintsOwnText;

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new DarkTextBoxAccessibleObject(this);
        }

        /// <summary>
        /// While the inner box is hidden it is not in the accessibility tree, so the panel
        /// stands in for it: a read-only text element with the label's name (the base class
        /// finds the preceding label) and the text as drawn, masked for a password.
        /// </summary>
        private sealed class DarkTextBoxAccessibleObject : ControlAccessibleObject
        {
            private readonly DarkTextBox _owner;

            public DarkTextBoxAccessibleObject(DarkTextBox owner)
                : base(owner)
            {
                _owner = owner;
            }

            public override AccessibleRole Role =>
                _owner._paintsOwnText ? AccessibleRole.Text : base.Role;

            public override string Value
            {
                get { return _owner._paintsOwnText ? _owner.DisplayText : base.Value; }
                set { base.Value = value; }
            }

            public override AccessibleStates State
            {
                get
                {
                    var state = base.State;
                    if (_owner._paintsOwnText)
                    {
                        state |= AccessibleStates.ReadOnly;
                        if (_owner.IsMasked)
                            state |= AccessibleStates.Protected;
                    }
                    return state;
                }
            }
        }

        public DarkTextBox()
        {
            Padding = _darkPadding;
            // The Text of this panel is the content of the inner box. Without this, WinForms
            // would use it as the panel's accessible name and hand a masked password to
            // screen readers and UI Automation clients in clear text. The inner TextBox
            // remains the accessible edit control.
            SetStyle(ControlStyles.UseTextForAccessibility, false);
            // The border is drawn in OnPaint, so a resize must repaint the whole panel, not
            // only the newly exposed strip.
            SetStyle(ControlStyles.ResizeRedraw, true);
            // The padding ring around the inner box is part of the text box to the user.
            Cursor = Cursors.IBeam;

            InnerTextBox.BorderStyle = BorderStyle.None;
            InnerTextBox.Dock = DockStyle.Fill;
            // The inner box stays a stock single-line TextBox: a multiline edit control
            // ignores UseSystemPasswordChar/PasswordChar (the password would show in clear
            // text), accepts line breaks, and wraps long values out of view. It also stays the
            // tab stop: this Panel is not selectable, so tab navigation, label mnemonics and a
            // dialog's initial focus reach the text box through the inner control.
            // A TextBox accepts any opaque BackColor (only Color.Transparent throws), so
            // RefreshThemeColors keeps its BackColor in sync with the panel's surface and the
            // two are visually indistinguishable.

            // The inner box inherits this panel's font; do not assign it. An assignment from the
            // panel's FontChanged comes before WinForms passes the change on and stops it there,
            // so the inner box would draw with the new font at the height of the default one and
            // cut off the bottom of the text.
            EnabledChanged += (s, e) => { InnerTextBox.Enabled = Enabled; RefreshThemeColors(); Invalidate(); };

            InnerTextBox.Enter += (s, e) => Invalidate();
            InnerTextBox.Leave += (s, e) => Invalidate();
            InnerTextBox.TextChanged += (s, e) =>
            {
                OnTextChanged(EventArgs.Empty);
                // While disabled in dark mode the text is drawn by this panel.
                if (!InnerTextBox.Visible)
                    Invalidate();
            };

            Controls.Add(InnerTextBox);

            // Start out in the current theme's layout; the theme applier refreshes it again.
            RefreshThemeColors();
        }

        // --- Forwarded properties (only those not present on Panel) ---

        public override string Text
        {
            get { return InnerTextBox.Text; }
            set { InnerTextBox.Text = value; }
        }

        public bool ReadOnly
        {
            get { return InnerTextBox.ReadOnly; }
            set
            {
                InnerTextBox.ReadOnly = value;
                RefreshThemeColors();
                Invalidate();
            }
        }

        public bool Multiline
        {
            get { return InnerTextBox.Multiline; }
            set { InnerTextBox.Multiline = value; }
        }

        public ScrollBars ScrollBars
        {
            get { return InnerTextBox.ScrollBars; }
            set { InnerTextBox.ScrollBars = value; }
        }

        public bool UseSystemPasswordChar
        {
            get { return InnerTextBox.UseSystemPasswordChar; }
            set { InnerTextBox.UseSystemPasswordChar = value; }
        }

        public char PasswordChar
        {
            get { return InnerTextBox.PasswordChar; }
            set { InnerTextBox.PasswordChar = value; }
        }

        public void SelectAll()
        {
            InnerTextBox.SelectAll();
        }

        /// <summary>
        /// Tab navigation reaches the inner text box directly (it is the tab stop, at the
        /// position of the TabIndex the designer assigns to this panel). A programmatic
        /// Focus() on the panel is forwarded so typing works immediately.
        /// </summary>
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (Enabled && !InnerTextBox.Focused)
                InnerTextBox.Focus();
        }

        /// <summary>
        /// A click on the padding ring around the inner box lands on this panel; treat it as
        /// a click on the text box.
        /// </summary>
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (InnerTextBox.CanFocus)
                InnerTextBox.Focus();
        }

        /// <summary>
        /// Applies the current theme's colors to the inner text box based on its
        /// enabled/readonly state.
        /// </summary>
        public void RefreshThemeColors()
        {
            var theme = UiTheme.Current;
            if (!theme.IsDark)
            {
                // Light mode is the stock text box: the inner box gets its own system border
                // back (with the OS hover and focus highlights) and fills the panel, which
                // draws nothing. With no explicit colors the inner box is window-colored when
                // editable and control-colored (gray) when read-only or disabled, and the OS
                // grays disabled text. The panel takes its container's color, so any slack
                // around the inner box (which keeps its own preferred height) is invisible.
                if (Padding != Padding.Empty)
                {
                    _darkPadding = Padding;
                    Padding = Padding.Empty;
                }
                InnerTextBox.BorderStyle = BorderStyle.Fixed3D;
                InnerTextBox.BackColor = Color.Empty;
                InnerTextBox.ForeColor = Color.Empty;
                InnerTextBox.Visible = true;
                _paintsOwnText = false;
                BackColor = Color.Empty;
                return;
            }

            if (Padding == Padding.Empty)
                Padding = _darkPadding;
            InnerTextBox.BorderStyle = BorderStyle.None;
            // A disabled edit control always draws its text in the system gray, whatever
            // ForeColor says, which is close to unreadable on the dark fill. While disabled
            // the inner box is hidden and OnPaint draws the text in the palette's color.
            InnerTextBox.Visible = Enabled;
            _paintsOwnText = !Enabled;

            var disabled = !Enabled || ReadOnly;
            var bg = disabled ? Color.FromArgb(0x24, 0x24, 0x24) : theme.Surface;
            BackColor = bg;
            InnerTextBox.BackColor = bg;
            InnerTextBox.ForeColor = disabled ? theme.SubtleText : theme.Text;
        }

        // --- Painting ---

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            // In light mode the inner box draws its own stock border.
            var theme = UiTheme.Current;
            if (!theme.IsDark)
                return;

            float scale = Win11Graphics.GetScale(DeviceDpi);
            float radius = 2.5f * scale;
            var g = e.Graphics;

            var parentBg = Parent != null ? Parent.BackColor : theme.Background;
            if (parentBg == Color.Empty || parentBg == Color.Transparent)
                parentBg = theme.Background;
            using (var bgBrush = new SolidBrush(parentBg))
                g.FillRectangle(bgBrush, ClientRectangle);

            var borderColor = InnerTextBox.Focused ? Color.FromArgb(0x52, 0x52, 0x52) : theme.BorderColor;
            if (!Enabled)
            {
                using (var pen = new Pen(borderColor))
                    g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
            else
            {
                Win11Graphics.FillAndDrawRoundedRect(g, ClientRectangle, 4f * scale, BackColor, borderColor);
            }

            // Windows 11 bottom underline indicator (1px subtle when idle, 2px accent when focused)
            if (Enabled && !ReadOnly)
            {
                int lineHeight = InnerTextBox.Focused ? Math.Max(2, (int)Math.Round(2f * scale)) : 1;
                var lineColor = InnerTextBox.Focused ? theme.Accent : Color.FromArgb(0x75, 0x75, 0x75);
                int inset = Math.Max(2, (int)Math.Round(2f * scale));
                int lineWidth = Width - inset * 2;
                if (lineWidth > 0)
                {
                    using (var lineBrush = new SolidBrush(lineColor))
                        g.FillRectangle(lineBrush, inset, Height - lineHeight, lineWidth, lineHeight);
                }
            }

            if (!Enabled)
                DrawDisabledText(g, theme);
        }

        /// <summary>
        /// Draws the text where the hidden inner box would show it: inside the padding,
        /// inset by the edit control's own left and right margins.
        /// </summary>
        private void DrawDisabledText(Graphics g, UiTheme theme)
        {
            var text = DisplayText;
            if (text.Length == 0)
                return;

            // A single line may run down to the border: the inner box keeps its preferred
            // height and extends into the bottom padding too, and at display scaling above
            // 100% the font's line is taller than what the scaled padding leaves.
            var bottom = InnerTextBox.Multiline ? Padding.Bottom : 1;
            var bounds = new Rectangle(
                Padding.Left, Padding.Top, Width - Padding.Horizontal, Height - Padding.Top - bottom);
            if (InnerTextBox.IsHandleCreated)
            {
                var margins = SendMessage(InnerTextBox.Handle, EmGetMargins, IntPtr.Zero, IntPtr.Zero).ToInt64();
                var left = (int)(margins & 0xFFFF);
                var right = (int)((margins >> 16) & 0xFFFF);
                bounds = new Rectangle(bounds.X + left, bounds.Y, bounds.Width - left - right, bounds.Height);
            }
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            var flags = TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            flags |= InnerTextBox.Multiline
                ? TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl
                : TextFormatFlags.SingleLine;
            switch (InnerTextBox.TextAlign)
            {
                case HorizontalAlignment.Right:
                    flags |= TextFormatFlags.Right;
                    break;
                case HorizontalAlignment.Center:
                    flags |= TextFormatFlags.HorizontalCenter;
                    break;
                default:
                    flags |= TextFormatFlags.Left;
                    break;
            }

            TextRenderer.DrawText(g, text, Font, bounds, theme.SubtleText, flags);
        }
    }

    /// <summary>
    /// A ListBox with a themed frame in dark mode. The stock 3D frame stays light in dark
    /// mode, and with no frame at all the list cannot be told from the page behind it, which
    /// has the same surface color. In dark mode the theme switches the list to the 1px
    /// FixedSingle frame, which is drawn in the non-client area in the system frame color;
    /// this control repaints that one pixel in the theme's border color. The client area,
    /// scrolling and scrollbars are left to the OS. In light mode it is a stock ListBox.
    /// </summary>
    public class DarkListBox : ListBox
    {
        private const int WmNcPaint = 0x0085;
        private const TextFormatFlags ItemFlags =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        public void ApplyTheme(UiTheme theme)
        {
            if (theme == null)
                throw new ArgumentNullException(nameof(theme));

            if (theme.IsDark)
            {
                DrawMode = DrawMode.OwnerDrawFixed;
                UpdateItemHeight();
            }
            else
            {
                DrawMode = DrawMode.Normal;
            }
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (DrawMode == DrawMode.OwnerDrawFixed)
                UpdateItemHeight();
        }

        private void UpdateItemHeight()
        {
            ItemHeight = Math.Max(15, Font.Height + 2);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var theme = UiTheme.Current;
            if (!theme.IsDark)
            {
                base.OnDrawItem(e);
                return;
            }

            bool selected = (e.State & DrawItemState.Selected) != 0 && e.Index >= 0;
            var backColor = selected ? theme.Selection : theme.Surface;
            using (var background = new SolidBrush(backColor))
                e.Graphics.FillRectangle(background, e.Bounds);

            if (e.Index >= 0 && e.Index < Items.Count)
            {
                var text = GetItemText(Items[e.Index]);
                var textColor = !Enabled ? theme.SubtleText
                    : selected ? theme.SelectionText
                    : theme.Text;
                var textBounds = new Rectangle(e.Bounds.X + 2, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 4), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, text, Font, textBounds, textColor, ItemFlags);
            }

            if ((e.State & DrawItemState.Focus) != 0 && (e.State & DrawItemState.NoFocusRect) == 0 && e.Index >= 0)
                ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, selected ? theme.SelectionText : theme.Text, backColor);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            if (m.Msg != WmNcPaint || BorderStyle != BorderStyle.FixedSingle)
                return;
            var theme = UiTheme.Current;
            if (!theme.IsDark)
                return;

            var hdc = GetWindowDC(Handle);
            if (hdc == IntPtr.Zero)
                return;
            try
            {
                using (var g = Graphics.FromHdc(hdc))
                using (var pen = new Pen(theme.BorderColor))
                    g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
            finally
            {
                ReleaseDC(Handle, hdc);
            }
        }
    }

    /// <summary>
    /// A NumericUpDown that draws a theme-aware border and replaces the light system spin
    /// buttons (which stay white in dark mode) with dark arrows. The spin buttons are a child
    /// window, so they are overpainted from their own Paint event. In light mode it defers to
    /// the stock WinForms appearance.
    /// </summary>
    public class DarkNumericUpDown : NumericUpDown
    {
        private const int WmPaint = 0x000F;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Control upDown = null;
            foreach (Control child in Controls)
            {
                if (child.GetType().Name == "UpDownButtons")
                {
                    upDown = child;
                    break;
                }
            }
            if (upDown != null)
            {
                // The handle can be re-created; do not stack a handler per creation.
                upDown.Paint -= OnUpDownButtonsPaint;
                upDown.Paint += OnUpDownButtonsPaint;
            }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            var theme = UiTheme.Current;
            if (!theme.IsDark || m.Msg != WmPaint)
                return;

            using (var g = Graphics.FromHwnd(Handle))
                ControlPaint.DrawBorder(g, ClientRectangle, theme.BorderColor, ButtonBorderStyle.Solid);
        }

        private void OnUpDownButtonsPaint(object sender, PaintEventArgs e)
        {
            var theme = UiTheme.Current;
            if (!theme.IsDark)
                return;

            // The Paint event comes from the UpDownButtons child window, so its graphics are
            // clipped to (and measured in) the child's client area, not the NumericUpDown's.
            var buttons = (Control)sender;
            var g = e.Graphics;
            var width = buttons.Width;
            var height = buttons.Height;

            using (var brush = new SolidBrush(Enabled ? theme.ButtonBackground : Color.FromArgb(0x26, 0x26, 0x28)))
                g.FillRectangle(brush, new Rectangle(0, 0, width, height));

            using (var pen = new Pen(theme.BorderColor))
                g.DrawLine(pen, 0, 0, 0, height - 1);

            var scale = Font.Height / 15f;
            var centerX = width / 2f;
            var upCenterY = height / 4f;
            var downCenterY = height * 3f / 4f;
            using (var brush = new SolidBrush(Enabled ? theme.Text : theme.SubtleText))
            {
                g.FillPolygon(brush, new[]
                {
                    new PointF(centerX - 4f * scale, upCenterY + 2f * scale),
                    new PointF(centerX + 4f * scale, upCenterY + 2f * scale),
                    new PointF(centerX, upCenterY - 3f * scale)
                });
                g.FillPolygon(brush, new[]
                {
                    new PointF(centerX - 4f * scale, downCenterY - 2f * scale),
                    new PointF(centerX + 4f * scale, downCenterY - 2f * scale),
                    new PointF(centerX, downCenterY + 3f * scale)
                });
            }
        }
    }

    /// <summary>
    /// A Label that draws readable muted text in dark mode when disabled, instead of the etched
    /// Win32 drop shadow WinForms hardcodes (SystemColors.GrayText) when Enabled is false. In
    /// light mode or when enabled it defers to the stock WinForms appearance.
    /// </summary>
    public class DarkLabel : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var theme = UiTheme.Current;
            if (theme.IsDark && !Enabled)
            {
                var bounds = new Rectangle(
                    Padding.Left,
                    Padding.Top,
                    ClientSize.Width - Padding.Horizontal,
                    ClientSize.Height - Padding.Vertical);
                TextRenderer.DrawText(e.Graphics, Text, Font, bounds, theme.SubtleText, CreateTextFlags(bounds));
                return;
            }

            base.OnPaint(e);
        }

        /// <summary>
        /// The flags the stock Label draws its text with, so a disabled label wraps, aligns
        /// and trims exactly like the enabled one it replaces.
        /// </summary>
        private TextFormatFlags CreateTextFlags(Rectangle bounds)
        {
            var flags = TextFormatFlags.Default;

            switch (TextAlign)
            {
                case ContentAlignment.TopCenter:
                case ContentAlignment.MiddleCenter:
                case ContentAlignment.BottomCenter:
                    flags |= TextFormatFlags.HorizontalCenter;
                    break;
                case ContentAlignment.TopRight:
                case ContentAlignment.MiddleRight:
                case ContentAlignment.BottomRight:
                    flags |= TextFormatFlags.Right;
                    break;
            }

            switch (TextAlign)
            {
                case ContentAlignment.MiddleLeft:
                case ContentAlignment.MiddleCenter:
                case ContentAlignment.MiddleRight:
                    flags |= TextFormatFlags.VerticalCenter;
                    break;
                case ContentAlignment.BottomLeft:
                case ContentAlignment.BottomCenter:
                case ContentAlignment.BottomRight:
                    flags |= TextFormatFlags.Bottom;
                    break;
            }

            if (!UseMnemonic)
                flags |= TextFormatFlags.NoPrefix;
            else if (!ShowKeyboardCues)
                flags |= TextFormatFlags.HidePrefix;
            if (AutoEllipsis)
                flags |= TextFormatFlags.EndEllipsis;
            if (RightToLeft == RightToLeft.Yes)
                flags |= TextFormatFlags.RightToLeft;

            // Like the stock Label, wrap only when the text does not fit on one line; an
            // auto-sized label is exactly as wide as its unwrapped text.
            var singleLine = TextRenderer.MeasureText(
                Text, Font, new Size(int.MaxValue, int.MaxValue), flags);
            if (singleLine.Width > bounds.Width || Text.IndexOf('\n') >= 0)
                flags |= TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;

            return flags;
        }
    }

    /// <summary>
    /// A DataGridViewCheckBoxCell that paints its own box and check mark in dark mode. The
    /// stock cell draws a light system checkbox (white in dark mode) that cannot be recolored
    /// through cell styles, so it is taken over here. In light mode it defers to the stock
    /// WinForms appearance.
    /// </summary>
    public class DarkCheckBoxCell : DataGridViewCheckBoxCell
    {
        protected override void Paint(
            Graphics graphics,
            Rectangle clipBounds,
            Rectangle cellBounds,
            int rowIndex,
            DataGridViewElementStates cellState,
            object value,
            object formattedValue,
            string errorText,
            DataGridViewCellStyle cellStyle,
            DataGridViewAdvancedBorderStyle advancedBorderStyle,
            DataGridViewPaintParts paintParts)
        {
            var theme = UiTheme.Current;
            if (!theme.IsDark)
            {
                base.Paint(
                    graphics, clipBounds, cellBounds, rowIndex, cellState, value, formattedValue,
                    errorText, cellStyle, advancedBorderStyle, paintParts);
                return;
            }

            // The stock cell paints everything but the check box itself: the background
            // (with the row selection color), the grid lines, the error icon and the focus
            // cue. Only the light system check box is replaced.
            base.Paint(
                graphics, clipBounds, cellBounds, rowIndex, cellState, value, formattedValue,
                errorText, cellStyle, advancedBorderStyle,
                paintParts & ~(DataGridViewPaintParts.ContentForeground | DataGridViewPaintParts.ContentBackground));
            if ((paintParts & DataGridViewPaintParts.ContentForeground) == 0)
                return;

            var g = graphics;
            var selected = (cellState & DataGridViewElementStates.Selected) != 0;

            float scale = cellStyle.Font.Height / 15f;
            int boxSize = Math.Max(9, (int)Math.Round(13 * scale));
            var boxRect = new Rectangle(
                cellBounds.Left + (cellBounds.Width - boxSize) / 2,
                cellBounds.Top + (cellBounds.Height - boxSize) / 2,
                boxSize, boxSize);

            var isChecked = formattedValue is bool formatted ? formatted
                : formattedValue is CheckState state ? state == CheckState.Checked
                : value is bool raw && raw;

            var fillColor = isChecked ? theme.Accent : theme.Surface;
            var borderColor = isChecked ? theme.Accent : theme.BorderColor;
            Win11Graphics.FillAndDrawRoundedRect(g, boxRect, 3f * scale, fillColor, borderColor);

            if (isChecked)
            {
                var oldSmoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var pen = new Pen(Color.White, Math.Max(1.5f, 1.8f * scale)))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new[]
                        {
                            new PointF(boxRect.Left + 2.8f * scale, boxRect.Top + 6.5f * scale),
                            new PointF(boxRect.Left + 5.3f * scale, boxRect.Top + 9.5f * scale),
                            new PointF(boxRect.Left + 10.2f * scale, boxRect.Top + 3.8f * scale)
                        });
                    }
                }
                finally
                {
                    g.SmoothingMode = oldSmoothing;
                }
            }
        }
    }

    /// <summary>
    /// A CheckBox that paints its own box, check mark, and caption in dark mode. The stock
    /// CheckBox draws a light system box (white in dark mode) and renders disabled captions in
    /// near-black, so both states are taken over here. In light mode it defers to the stock
    /// WinForms appearance.
    /// </summary>
    public class DarkCheckBox : CheckBox
    {
        private const TextFormatFlags CaptionFlags =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        // The stock 9pt box is 13x13 with a 4px gap to the caption; scale with the font so the
        // control keeps those proportions at every DPI.
        private float GlyphScale => Font.Height / 15f;

        private int BoxSize => Math.Max(9, (int)Math.Round(13 * GlyphScale));

        private int TextGap => Math.Max(2, (int)Math.Round(4 * GlyphScale));

        // Where the caption starts: a 1px inset, the box, and the gap.
        private int CaptionLeft => 1 + BoxSize + TextGap;

        /// <summary>
        /// The stock preferred size is computed for the stock glyph layout. The custom dark
        /// layout places the caption slightly further right as the font grows, so an
        /// auto-sized check box must be at least wide enough for it, or the caption would be
        /// cut off with an ellipsis at display scaling above 100%.
        /// </summary>
        public override Size GetPreferredSize(Size proposedSize)
        {
            var size = base.GetPreferredSize(proposedSize);
            if (!UiTheme.Current.IsDark || Appearance != Appearance.Normal)
                return size;

            var caption = TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, int.MaxValue), CaptionFlags);
            return new Size(Math.Max(size.Width, CaptionLeft + caption.Width), size.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var theme = UiTheme.Current;
            if (!theme.IsDark || Appearance != Appearance.Normal)
            {
                base.OnPaint(e);
                return;
            }

            var g = e.Graphics;
            using (var background = new SolidBrush(BackColor))
                g.FillRectangle(background, ClientRectangle);

            float scale = GlyphScale;
            int boxSize = BoxSize;
            int textGap = TextGap;
            var boxRect = new Rectangle(1, (Height - boxSize) / 2, boxSize, boxSize);

            bool isChecked = CheckState != CheckState.Unchecked;
            var fillColor = !Enabled
                ? (isChecked ? Color.FromArgb(0x45, 0x45, 0x45) : Color.FromArgb(0x24, 0x24, 0x24))
                : (isChecked ? theme.Accent : theme.Surface);
            var borderColor = !Enabled
                ? Color.FromArgb(0x3A, 0x3A, 0x3A)
                : (isChecked ? theme.Accent : theme.BorderColor);
            var checkColor = Enabled ? Color.White : theme.SubtleText;
            var textColor = Enabled ? ForeColor : theme.SubtleText;

            Win11Graphics.FillAndDrawRoundedRect(g, boxRect, 3f * scale, fillColor, borderColor);

            if (CheckState == CheckState.Checked)
            {
                var oldSmoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var pen = new Pen(checkColor, Math.Max(1.5f, 1.8f * scale)))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new[]
                        {
                            new PointF(boxRect.Left + 2.8f * scale, boxRect.Top + 6.5f * scale),
                            new PointF(boxRect.Left + 5.3f * scale, boxRect.Top + 9.5f * scale),
                            new PointF(boxRect.Left + 10.2f * scale, boxRect.Top + 3.8f * scale)
                        });
                    }
                }
                finally
                {
                    g.SmoothingMode = oldSmoothing;
                }
            }
            else if (CheckState == CheckState.Indeterminate)
            {
                var inset = Math.Max(3, (int)Math.Round(3.5f * scale));
                using (var fill = new SolidBrush(checkColor))
                    g.FillRectangle(fill, boxRect.Left + inset, boxRect.Top + (boxRect.Height - 2) / 2,
                        boxRect.Width - 2 * inset + 1, 2);
            }

            const TextFormatFlags textFlags = CaptionFlags;
            var textRect = new Rectangle(boxRect.Right + textGap, 0, Width - boxRect.Right - textGap, Height);
            TextRenderer.DrawText(g, Text, Font, textRect, textColor, textFlags);

            // The stock check box outlines its caption while it has the keyboard focus; without
            // this nothing shows which check box Space will toggle.
            if (Focused && ShowFocusCues && textRect.Width > 0)
            {
                var textSize = TextRenderer.MeasureText(g, Text, Font, textRect.Size, textFlags);
                var focusRect = new Rectangle(
                    textRect.Left - 1,
                    Math.Max(0, (Height - textSize.Height) / 2),
                    Math.Min(textSize.Width, textRect.Width) + 1,
                    Math.Min(textSize.Height, Height));
                ControlPaint.DrawFocusRectangle(g, focusRect, textColor, BackColor);
            }
        }
    }

    /// <summary>
    /// A GroupBox that draws a subtle dark border and caption in dark mode instead of the light
    /// system border. The stock GroupBox border is drawn by the OS visual style and cannot be
    /// recolored with a plain BackColor, so this control takes over painting. In light mode it
    /// defers to the stock WinForms appearance.
    /// </summary>
    public class DarkGroupBox : GroupBox
    {
        public DarkGroupBox()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var theme = UiTheme.Current;
            if (!theme.IsDark)
            {
                base.OnPaint(e);
                return;
            }

            // Fill the background.
            using (var background = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(background, ClientRectangle);

            // Draw a rounded border with a gap in the top line for the caption.
            var top = Font.Height / 2;
            var boxRect = new Rectangle(1, top, Math.Max(1, Width - 3), Math.Max(1, Height - top - 2));
            float radius = 6f * Win11Graphics.GetScale(DeviceDpi);
            Win11Graphics.FillAndDrawRoundedRect(e.Graphics, boxRect, radius, Color.Empty, theme.BorderColor);

            var gapStart = 8;
            var gapEnd = string.IsNullOrEmpty(Text)
                ? gapStart
                : Math.Min(Width - 4, gapStart + TextRenderer.MeasureText(
                    e.Graphics, Text, Font, new Size(int.MaxValue, int.MaxValue), CaptionFlags).Width);
            if (gapEnd > gapStart)
            {
                using (var clearBrush = new SolidBrush(BackColor))
                    e.Graphics.FillRectangle(clearBrush, gapStart, top - 1, gapEnd - gapStart, 4);
            }

            // Draw the caption.
            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                new Rectangle(7, 0, Width - 14, Font.Height),
                ForeColor,
                CaptionFlags);
        }

        private const TextFormatFlags CaptionFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter;
    }

    /// <summary>
    /// A ProgressBar that paints itself in dark mode. A visual-styled progress bar ignores
    /// BackColor and ForeColor, and the dark Explorer window theme has no progress bar part,
    /// so the stock bar stays light. In dark mode this control takes over painting (track,
    /// border and bar from the palette) and animates the marquee itself, since the native
    /// animation is not drawn while the control is user-painted. In light mode it is a stock
    /// ProgressBar.
    /// </summary>
    public class DarkProgressBar : ProgressBar
    {
        private readonly Timer _marqueeTimer = new Timer();
        private int _marqueeOffset;

        public DarkProgressBar()
        {
            _marqueeTimer.Tick += (s, e) =>
            {
                var width = ClientSize.Width;
                _marqueeOffset += Math.Max(1, width / 40);
                if (_marqueeOffset >= width)
                    _marqueeOffset = -MarqueeBlockWidth;
                Invalidate();
            };
        }

        private int MarqueeBlockWidth => Math.Max(8, ClientSize.Width / 4);

        /// <summary>
        /// Switches between stock and owner painting. Called by the theme applier.
        /// </summary>
        public void ApplyTheme(UiTheme theme)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, theme.IsDark);
            // Already the default for a control; stated because the marquee repaints many
            // times a second and a separate background erase would make it flicker.
            if (theme.IsDark)
                SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            UpdateStyles();
            UpdateMarqueeTimer();
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateMarqueeTimer();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            _marqueeTimer.Stop();
            base.OnHandleDestroyed(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            UpdateMarqueeTimer();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _marqueeTimer.Dispose();
            base.Dispose(disposing);
        }

        // The marquee only needs to run while a user-painted bar is on screen.
        private void UpdateMarqueeTimer()
        {
            var run = GetStyle(ControlStyles.UserPaint) && IsHandleCreated && Visible && !DesignMode &&
                      Style == ProgressBarStyle.Marquee && MarqueeAnimationSpeed > 0;
            if (run)
            {
                _marqueeTimer.Interval = Math.Max(15, MarqueeAnimationSpeed);
                if (!_marqueeTimer.Enabled)
                    _marqueeOffset = -MarqueeBlockWidth;
            }
            _marqueeTimer.Enabled = run;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var theme = UiTheme.Current;
            if (!theme.IsDark)
            {
                base.OnPaint(e);
                return;
            }

            var g = e.Graphics;
            using (var track = new SolidBrush(theme.Surface))
                g.FillRectangle(track, ClientRectangle);

            var inner = Rectangle.Inflate(ClientRectangle, -1, -1);
            Rectangle bar;
            if (Style == ProgressBarStyle.Marquee)
            {
                bar = new Rectangle(inner.Left + _marqueeOffset, inner.Top, MarqueeBlockWidth, inner.Height);
            }
            else
            {
                var range = Maximum - Minimum;
                var fraction = range > 0 ? (Value - Minimum) / (double)range : 0d;
                bar = new Rectangle(inner.Left, inner.Top, (int)Math.Round(inner.Width * fraction), inner.Height);
            }
            bar.Intersect(inner);
            if (bar.Width > 0 && bar.Height > 0)
            {
                using (var fill = new SolidBrush(theme.Accent))
                    g.FillRectangle(fill, bar);
            }

            using (var border = new Pen(theme.BorderColor))
                g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }
    }
}
