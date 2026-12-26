using System.Drawing.Drawing2D;

namespace KiwiHub;

/// <summary>Galerie compacte : une capture a la fois, fleches, compteur ; clic = plein ecran.</summary>
public sealed class ImageGallery : Control
{
    private const int CaptionHeight = 26;
    private const int ArrowWidth = 34;
    private const int MaxImages = 12;

    private readonly List<ModImage> _images = new();
    private int _index;
    private Image? _bitmap;
    private int _loadId;
    private CancellationTokenSource? _cts;
    private bool _loading;
    private bool _failed;
    private Point _mouse = new(-1, -1);
    private Rectangle _prevRect, _nextRect;

    public ImageGallery()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Panel;
        Font = new Font("Segoe UI", 8.5f);
        Visible = false;
    }

    public int Count => _images.Count;

    public void SetImages(IEnumerable<ModImage>? images)
    {
        Cancel();
        DisposeBitmap();
        _images.Clear();
        if (images != null)
            foreach (var img in images)
                if (ImageCache.IsSupportedUrl(img.Url) && _images.Count < MaxImages)
                    _images.Add(img);
        _index = 0;
        _failed = false;
        Visible = _images.Count > 0;
        _ = LoadCurrentAsync();
    }

    public void Clear() => SetImages(null);

    private void Cancel()
    {
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose();
        _cts = null;
    }

    private void DisposeBitmap()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }

    private async Task LoadCurrentAsync()
    {
        Cancel();
        DisposeBitmap();
        _failed = false;
        _loading = _images.Count > 0;
        int id = ++_loadId;
        Invalidate();
        if (_images.Count == 0) return;

        var cts = new CancellationTokenSource();
        _cts = cts;
        var url = _images[_index].Url;
        int w = 640, h = 320;
        try
        {
            var bmp = await ImageCache.GetScaledAsync(url, w, h, cts.Token);
            if (id != _loadId || IsDisposed) { bmp?.Dispose(); return; }
            _bitmap = bmp;
            _loading = false;
            _failed = bmp == null;
            Invalidate();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (id == _loadId) { _loading = false; _failed = true; Invalidate(); }
            AppPaths.Log("Galerie : " + ex.Message);
        }
    }

    private void Step(int delta)
    {
        if (_images.Count <= 1) return;
        _index = (_index + delta + _images.Count) % _images.Count;
        _ = LoadCurrentAsync();
    }

    private void LayoutArrows()
    {
        int h = Math.Max(0, Height - CaptionHeight);
        if (_images.Count > 1 && h > 40)
        {
            _prevRect = new Rectangle(6, (h - 36) / 2, ArrowWidth, 36);
            _nextRect = new Rectangle(Width - ArrowWidth - 6, (h - 36) / 2, ArrowWidth, 36);
        }
        else
        {
            _prevRect = _nextRect = Rectangle.Empty;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutArrows();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var full = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Theme.Round(full, 6))
        using (var fill = new SolidBrush(Theme.Background))
            g.FillPath(fill, path);

        LayoutArrows();
        int imgH = Math.Max(0, Height - CaptionHeight);
        if (_bitmap != null)
        {
            double scale = Math.Min(1.0, Math.Min((double)Math.Max(1, Width - 16) / _bitmap.Width, (double)Math.Max(1, imgH - 8) / _bitmap.Height));
            int w = Math.Max(1, (int)Math.Round(_bitmap.Width * scale));
            int h = Math.Max(1, (int)Math.Round(_bitmap.Height * scale));
            var dest = new Rectangle((Width - w) / 2, Math.Max(2, (imgH - h) / 2), w, h);
            g.DrawImage(_bitmap, dest);
        }
        else
        {
            string msg = _loading ? "Chargement de l'image…" : (_failed ? "Image indisponible" : "");
            if (msg.Length > 0)
                TextRenderer.DrawText(g, msg, Font, new Rectangle(12, 0, Math.Max(10, Width - 24), Math.Max(10, imgH)), Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        if (_images.Count > 0)
        {
            var img = _images[_index];
            string caption = string.IsNullOrWhiteSpace(img.Caption) ? "Clique sur l'image pour l'agrandir" : img.Caption.Trim();
            var capRect = new Rectangle(12, Height - CaptionHeight, Math.Max(10, Width - 24), CaptionHeight);
            TextRenderer.DrawText(g, caption, Font, capRect, Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        if (_images.Count > 1)
        {
            string counter = $"{_index + 1}/{_images.Count}";
            var size = TextRenderer.MeasureText(g, counter, Font);
            var r = new Rectangle(Width - size.Width - 18, 8, size.Width + 12, size.Height + 4);
            using (var bg = new SolidBrush(Color.FromArgb(205, 15, 17, 21)))
            using (var bp = Theme.Round(r, 6))
                g.FillPath(bg, bp);
            TextRenderer.DrawText(g, counter, Font, r, Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            DrawArrow(g, _prevRect, false, _prevRect.Contains(_mouse));
            DrawArrow(g, _nextRect, true, _nextRect.Contains(_mouse));
        }

        using (var pen = new Pen(Theme.Border))
        using (var path = Theme.Round(full, 6))
            g.DrawPath(pen, path);
    }

    private static void DrawArrow(Graphics g, Rectangle r, bool right, bool hot)
    {
        if (r.IsEmpty) return;
        using (var fill = new SolidBrush(hot ? Color.FromArgb(235, 48, 55, 69) : Color.FromArgb(200, 15, 17, 21)))
        using (var path = Theme.Round(r, 6))
            g.FillPath(fill, path);
        using var pen = new Pen(hot ? Theme.Banana : Theme.Text, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
        float dx = right ? 4f : -4f;
        g.DrawLines(pen, new[] { new PointF(cx - dx, cy - 6), new PointF(cx + dx, cy), new PointF(cx - dx, cy + 6) });
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var old = _mouse;
        _mouse = e.Location;
        bool overArrow = _prevRect.Contains(_mouse) || _nextRect.Contains(_mouse);
        Cursor = overArrow || _bitmap != null ? Cursors.Hand : Cursors.Default;
        if (_prevRect.Contains(old) != _prevRect.Contains(_mouse) || _nextRect.Contains(old) != _nextRect.Contains(_mouse))
            Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _mouse = new Point(-1, -1);
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left || _images.Count == 0) return;
        if (_prevRect.Contains(e.Location)) { Step(-1); return; }
        if (_nextRect.Contains(e.Location)) { Step(1); return; }
        if (_bitmap == null) return;
        using var dialog = new ImageViewerDialog(_images, _index);
        dialog.ShowDialog(FindForm());
        if (dialog.Index != _index)
        {
            _index = dialog.Index;
            _ = LoadCurrentAsync();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_images.Count > 1) Step(e.Delta > 0 ? -1 : 1);
    }
}

/// <summary>Visionneuse plein format : navigation clavier (fleches), molette, Echap pour fermer.</summary>
public sealed class ImageViewerDialog : Form
{
    private readonly List<ModImage> _images;
    private readonly PictureBox _picture = new();
    private readonly Label _caption = new();
    private readonly KiwiButton _prevBtn = new();
    private readonly KiwiButton _nextBtn = new();
    private readonly KiwiButton _closeBtn = new();
    private readonly Panel _bar = new();
    private CancellationTokenSource? _cts;
    private Image? _current;
    private int _loadId;
    private bool _loading;

    public int Index { get; private set; }

    public ImageViewerDialog(List<ModImage> images, int index)
    {
        _images = images.ToList();
        Index = index;
        Text = "Capture";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(940, 660);
        MinimumSize = new Size(640, 480);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        Icon = Mascot.AppIcon;
        KeyPreview = true;

        _picture.Dock = DockStyle.Fill;
        _picture.BackColor = Theme.Sidebar;
        _picture.SizeMode = PictureBoxSizeMode.Zoom;
        _picture.MouseWheel += (_, e) => { if (_images.Count > 1) ShowIndex(e.Delta > 0 ? Index - 1 : Index + 1); };
        _picture.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowIndex(Index + 1); };
        Controls.Add(_picture);

        _bar.Dock = DockStyle.Bottom;
        _bar.Height = 56;
        _bar.BackColor = Theme.Background;
        _bar.Resize += (_, _) => LayoutBar();

        _prevBtn.Text = "‹ Précédente";
        _prevBtn.Size = new Size(112, 38);
        _prevBtn.Click += (_, _) => ShowIndex(Index - 1);
        _nextBtn.Text = "Suivante ›";
        _nextBtn.Size = new Size(112, 38);
        _nextBtn.Click += (_, _) => ShowIndex(Index + 1);
        _closeBtn.Text = "Fermer";
        _closeBtn.Size = new Size(88, 38);
        _closeBtn.Click += (_, _) => Close();
        _caption.AutoEllipsis = true;
        _caption.UseMnemonic = false;
        _caption.ForeColor = Theme.SoftText;
        _caption.BackColor = Theme.Background;
        _caption.TextAlign = ContentAlignment.MiddleLeft;

        _bar.Controls.Add(_caption);
        _bar.Controls.Add(_prevBtn);
        _bar.Controls.Add(_nextBtn);
        _bar.Controls.Add(_closeBtn);
        Controls.Add(_bar);
        LayoutBar();

        CancelButton = null;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.Left) ShowIndex(Index - 1);
            else if (e.KeyCode == Keys.Right) ShowIndex(Index + 1);
        };
        FormClosed += (_, _) =>
        {
            try { _cts?.Cancel(); } catch { }
            _cts?.Dispose();
            _current?.Dispose();
            _current = null;
        };
        Shown += (_, _) => _ = LoadAsync();
    }

    private void LayoutBar()
    {
        int w = _bar.ClientSize.Width;
        _prevBtn.Location = new Point(12, 9);
        _closeBtn.Location = new Point(Math.Max(12, w - 100), 9);
        _nextBtn.Location = new Point(Math.Max(12, _closeBtn.Left - 8 - 112), 9);
        int capX = _prevBtn.Right + 12;
        _caption.Location = new Point(capX, 9);
        _caption.Size = new Size(Math.Max(10, _nextBtn.Left - 12 - capX), 38);
    }

    private void ShowIndex(int index)
    {
        if (_images.Count == 0) return;
        Index = (index % _images.Count + _images.Count) % _images.Count;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var cts = _cts;
        int id = ++_loadId;
        _loading = true;
        _current?.Dispose();
        _current = null;
        _picture.Image = null;
        UpdateCaption();
        if (_images.Count == 0) return;

        try
        {
            var bmp = await ImageCache.GetScaledAsync(_images[Index].Url, 1600, 1100, cts.Token);
            if (id != _loadId || IsDisposed) { bmp?.Dispose(); return; }
            _current = bmp;
            _loading = false;
            _picture.Image = bmp;
            UpdateCaption();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (id == _loadId) { _loading = false; UpdateCaption(); }
            AppPaths.Log("Visionneuse : " + ex.Message);
        }
    }

    private void UpdateCaption()
    {
        if (_images.Count == 0) { _caption.Text = ""; return; }
        var img = _images[Index];
        var caption = string.IsNullOrWhiteSpace(img.Caption) ? "Capture" : img.Caption.Trim();
        string suffix = _loading ? "  ·  chargement…" : (_current == null ? "  ·  image indisponible" : "");
        _caption.Text = $"{Index + 1}/{_images.Count}  ·  {caption}{suffix}";
        _prevBtn.Enabled = _images.Count > 1;
        _nextBtn.Enabled = _images.Count > 1;
        _prevBtn.Visible = _images.Count > 1;
        _nextBtn.Visible = _images.Count > 1;
        LayoutBar();
    }
}
