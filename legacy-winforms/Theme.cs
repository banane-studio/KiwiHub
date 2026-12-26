using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace KiwiHub;

public static class Theme
{
    public static readonly Color Background = Color.FromArgb(21, 23, 28);
    public static readonly Color Sidebar = Color.FromArgb(15, 17, 21);
    public static readonly Color Panel = Color.FromArgb(29, 32, 39);
    public static readonly Color PanelHi = Color.FromArgb(41, 46, 57);
    public static readonly Color Header = Color.FromArgb(35, 39, 47);
    public static readonly Color Input = Color.FromArgb(35, 40, 48);
    public static readonly Color Selection = Color.FromArgb(48, 55, 69);
    public static readonly Color Text = Color.FromArgb(242, 244, 248);
    public static readonly Color SoftText = Color.FromArgb(203, 211, 224);
    public static readonly Color Muted = Color.FromArgb(154, 163, 178);
    public static readonly Color Banana = Color.FromArgb(255, 210, 63);
    public static readonly Color BananaHi = Color.FromArgb(255, 226, 120);
    public static readonly Color Kiwi = Color.FromArgb(139, 195, 74);
    public static readonly Color Orange = Color.FromArgb(232, 134, 46);
    public static readonly Color Border = Color.FromArgb(46, 52, 64);
    public static readonly Color Danger = Color.FromArgb(255, 118, 118);
    public static readonly Color Success = Color.FromArgb(126, 217, 143);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = radius * 2f;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void EnableDoubleBuffer(Control c)
    {
        typeof(Control)
            .GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(c, true);
    }

    public static void DarkTitleBar(IntPtr hwnd)
    {
        try
        {
            int on = 1;
            // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+/Win11), 19 = ancien attribut (Win10 1809/1903)
            if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));

            // Force la couleur de la barre de titre (ignore la couleur d'accentuation de Windows)
            int caption = ColorRef(Sidebar);
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
            int text = ColorRef(Text);
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int)); // DWMWA_TEXT_COLOR
        }
        catch { }
    }

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Apply(Control root)
    {
        foreach (Control control in root.Controls)
        {
            switch (control)
            {
                case KiwiButton:
                case KiwiListBox:
                case KiwiListView:
                case KiwiDropDown:
                case Card:
                case MascotPanel:
                case NavButton:
                case Pill:
                    break;
                case Button button:
                    var accent = (button.Tag as string) == "accent";
                    button.FlatStyle = FlatStyle.Flat;
                    button.UseVisualStyleBackColor = false;
                    button.FlatAppearance.BorderColor = Border;
                    button.BackColor = accent ? Banana : PanelHi;
                    button.ForeColor = accent ? Color.FromArgb(25, 25, 25) : Text;
                    break;
                case TextBox textBox:
                    textBox.BackColor = Input;
                    textBox.ForeColor = Text;
                    textBox.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case ListBox listBox:
                    listBox.BackColor = Panel;
                    listBox.ForeColor = Text;
                    listBox.BorderStyle = BorderStyle.None;
                    break;
                case ListView listView:
                    listView.BackColor = Panel;
                    listView.ForeColor = Text;
                    listView.BorderStyle = BorderStyle.None;
                    break;
                case ComboBox comboBox:
                    comboBox.BackColor = Input;
                    comboBox.ForeColor = Text;
                    comboBox.FlatStyle = FlatStyle.Flat;
                    break;
                case Label label when label.ForeColor == SystemColors.ControlText:
                    label.ForeColor = Text;
                    break;
                case TabPage:
                    control.BackColor = Background;
                    control.ForeColor = Text;
                    break;
            }

            if (control.HasChildren) Apply(control);
        }
    }
}

public static class Prompt
{
    public static string? Show(string title, string label, string initial = "")
    {
        using var form = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(412, 156),
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            BackColor = Theme.Background,
            ForeColor = Theme.Text,
            Font = new Font("Segoe UI", 9.5f),
            Icon = Mascot.AppIcon
        };

        var pose = new PictureBox
        {
            Image = Mascot.Get(MascotPose.Thinking),
            SizeMode = PictureBoxSizeMode.Zoom,
            Location = new Point(16, 52),
            Size = new Size(60, 60),
            BackColor = Theme.Background
        };

        var text = new Label
        {
            Text = label,
            Location = new Point(92, 20),
            Size = new Size(300, 22),
            ForeColor = Theme.Text,
            BackColor = Theme.Background
        };

        var input = new TextBox
        {
            Text = initial,
            Location = new Point(92, 46),
            Size = new Size(302, 28),
            BackColor = Theme.Input,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle
        };

        var ok = new KiwiButton
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(206, 104),
            Size = new Size(88, 36),
            Tag = "accent"
        };

        var cancel = new KiwiButton
        {
            Text = "Annuler",
            DialogResult = DialogResult.Cancel,
            Location = new Point(304, 104),
            Size = new Size(90, 36)
        };

        form.Controls.Add(pose);
        form.Controls.Add(text);
        form.Controls.Add(input);
        form.Controls.Add(ok);
        form.Controls.Add(cancel);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        form.HandleCreated += (_, _) => Theme.DarkTitleBar(form.Handle);

        return form.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(input.Text)
            ? input.Text.Trim()
            : null;
    }
}
