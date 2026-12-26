using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace KiwiHub;

internal static class NativeTheme
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    public static extern int SetWindowTheme(IntPtr hWnd, string? subAppName, string? subIdList);
}

/// <summary>Bouton plat arrondi avec survol / pression (accent = jaune banane via Tag="accent").</summary>
public sealed class KiwiButton : Button
{
    private bool _hover, _down;

    public KiwiButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = new Font("Segoe UI Semibold", 9.5f);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Background);

        bool accent = (Tag as string) == "accent";
        Color fill, border, fore;
        if (accent)
        {
            fill = !Enabled ? Color.FromArgb(112, 98, 50) : _down ? Color.FromArgb(224, 178, 43) : _hover ? Theme.BananaHi : Theme.Banana;
            border = fill;
            fore = Color.FromArgb(28, 24, 12);
        }
        else
        {
            fill = !Enabled ? Color.FromArgb(31, 35, 42) : _down ? Color.FromArgb(28, 32, 40) : _hover ? Color.FromArgb(46, 52, 64) : Color.FromArgb(36, 41, 50);
            border = !Enabled ? Color.FromArgb(42, 47, 57) : _hover ? Color.FromArgb(84, 95, 116) : Theme.Border;
            fore = !Enabled ? Color.FromArgb(104, 112, 126) : Theme.Text;
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(rect, 8f);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        using (var p = new Pen(border, 1f)) g.DrawPath(p, path);

        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height - 1), fore, flags);

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3), fore, fill);
    }
}

/// <summary>Barre de progression fine (piste sombre, remplissage banane).</summary>
public sealed class KiwiProgressBar : Control
{
    private double _value;

    public KiwiProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Height = 8;
        Visible = false;
        TabStop = false;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0, 1); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Background);
        var track = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.Round(track, Height / 2f))
        using (var b = new SolidBrush(Theme.Input)) g.FillPath(b, path);
        if (_value <= 0) return;
        float w = Math.Max(Height, (float)((Width - 2) * _value));
        var fill = new RectangleF(1f, 1f, Math.Min(Width - 2, w), Height - 2);
        using var fpath = Theme.Round(fill, (Height - 2) / 2f);
        using var fb = new SolidBrush(Theme.Banana);
        g.FillPath(fb, fpath);
    }
}

/// <summary>Liste deroulante sombre avec surbrillance arrondie et barre banane.</summary>
public sealed class KiwiListBox : ListBox
{
    public KiwiListBox()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 34;
        BorderStyle = BorderStyle.None;
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 10f);
        IntegralHeight = false;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { NativeTheme.SetWindowTheme(Handle, "DarkMode_Explorer", "ScrollBar"); } catch { }
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(BackColor)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= Items.Count) return;

        bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var row = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 4, e.Bounds.Height - 4);
        if (sel)
        {
            using var path = Theme.Round(row, 7f);
            using var sb = new SolidBrush(Theme.PanelHi);
            g.FillPath(sb, path);
            using var bar = new SolidBrush(Theme.Banana);
            g.FillRectangle(bar, 6, row.Y + 7, 3, row.Height - 14);
        }

        var text = GetItemText(Items[e.Index]);
        var tr = new Rectangle(row.X + 16, row.Y, row.Width - 22, row.Height);
        TextRenderer.DrawText(g, text, Font, tr, sel ? Theme.Text : Theme.SoftText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Une ligne de KiwiListView : cellules texte + objet associe + case a cocher optionnelle.</summary>
public sealed class KiwiRow
{
    public string[] Cells { get; }
    public object? Tag { get; set; }
    public bool Checked { get; set; }

    public KiwiRow(params string[] cells) { Cells = cells; }
}

/// <summary>Collection de lignes de KiwiListView (notifie le controle a chaque changement).</summary>
public sealed class KiwiRowList
{
    private readonly List<KiwiRow> _items = new();
    private readonly Action _changed;

    internal KiwiRowList(Action changed) { _changed = changed; }

    public int Count => _items.Count;
    public KiwiRow this[int index] => _items[index];
    public void Add(KiwiRow row) { _items.Add(row); _changed(); }
    public void Clear() { if (_items.Count == 0) return; _items.Clear(); _changed(); }
    public void RemoveAt(int index) { _items.RemoveAt(index); _changed(); }
    public int IndexOf(KiwiRow row) => _items.IndexOf(row);
}

/// <summary>Colonnes de KiwiListView.</summary>
public sealed class KiwiColumnList
{
    private readonly List<Column> _cols = new();

    public int Count => _cols.Count;
    internal Column this[int index] => _cols[index];

    public void Add(string text, int width, HorizontalAlignment align = HorizontalAlignment.Left) =>
        _cols.Add(new Column { Text = text, Width = width, Align = align });

    internal sealed class Column
    {
        public string Text = "";
        public int Width;
        public HorizontalAlignment Align;
    }
}

/// <summary>Tableau en details entierement dessine (en-tetes, lignes, survol, selection, molette, clavier).</summary>
public sealed class KiwiListView : Control
{
    private const int HeaderHeight = 36;
    private const int RowHeight = 34;
    private const int ScrollReserve = 12;
    private const int CheckboxWidth = 28;
    private const int CheckboxLeft = 8;

    private readonly KiwiColumnList _columns = new();
    private readonly KiwiRowList _items;
    private int _selected = -1, _notified = -2, _hover = -1, _scrollY, _updateLevel, _wheelRemainder;
    private bool _focused;

    public KiwiListView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        _items = new KiwiRowList(OnRowsChanged);
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        TabStop = true;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public KiwiColumnList Columns => _columns;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public KiwiRowList Items => _items;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string EmptyText { get; set; } = "";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            int idx = value < 0 || value >= _items.Count ? -1 : value;
            if (idx != _selected)
            {
                _selected = idx;
                if (idx >= 0) EnsureVisible(idx);
                Invalidate();
            }
            RaiseSelectionIfChanged();
        }
    }

    public KiwiRow? SelectedRow => _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;

    /// <summary>Affiche une case a cocher par ligne (colonne 0) et dans l'en-tete (tout cocher / decocher).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checkboxes { get; set; }

    public event EventHandler? SelectedIndexChanged;
    public event EventHandler? CheckedChanged;

    public List<KiwiRow> CheckedRows
    {
        get
        {
            var list = new List<KiwiRow>();
            for (int i = 0; i < _items.Count; i++)
                if (_items[i].Checked) list.Add(_items[i]);
            return list;
        }
    }

    public void ToggleAllChecked()
    {
        bool target = CheckedRows.Count < _items.Count;
        for (int i = 0; i < _items.Count; i++) _items[i].Checked = target;
        Invalidate();
        CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleChecked(int index)
    {
        if (index < 0 || index >= _items.Count) return;
        _items[index].Checked = !_items[index].Checked;
        Invalidate();
        CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    public void BeginUpdate() => _updateLevel++;

    public void EndUpdate()
    {
        if (_updateLevel > 0) _updateLevel--;
        if (_updateLevel == 0)
        {
            ClampScroll();
            Invalidate();
            RaiseSelectionIfChanged();
        }
    }

    /// <summary>Conservee pour compatibilite : la derniere colonne s'etire automatiquement.</summary>
    public void FillLastColumn() => Invalidate();

    private void OnRowsChanged()
    {
        _selected = -1;
        _notified = -2;
        _hover = -1;
        _scrollY = 0;
        if (_updateLevel == 0)
        {
            Invalidate();
            RaiseSelectionIfChanged();
        }
    }

    private void RaiseSelectionIfChanged()
    {
        if (_updateLevel > 0 || _notified == _selected) return;
        _notified = _selected;
        SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    private int MaxScroll => Math.Max(0, _items.Count * RowHeight - Math.Max(0, Height - HeaderHeight));
    private bool NeedsScroll => MaxScroll > 0;
    private int ContentWidth => Math.Max(0, Width - (NeedsScroll ? ScrollReserve : 0));

    private void ClampScroll() => _scrollY = Math.Min(Math.Max(0, _scrollY), MaxScroll);

    private void EnsureVisible(int index)
    {
        int top = index * RowHeight;
        int view = Math.Max(RowHeight, Height - HeaderHeight);
        if (top < _scrollY) _scrollY = top;
        else if (top + RowHeight > _scrollY + view) _scrollY = top + RowHeight - view;
        ClampScroll();
    }

    private int RowAt(int y)
    {
        if (y < HeaderHeight) return -1;
        int idx = (_scrollY + y - HeaderHeight) / RowHeight;
        return idx >= 0 && idx < _items.Count ? idx : -1;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ClampScroll();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = RowAt(e.Y);
        if (idx != _hover)
        {
            _hover = idx;
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != -1)
        {
            _hover = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left)
        {
            if (Checkboxes && e.X <= CheckboxWidth)
            {
                if (e.Y < HeaderHeight) { ToggleAllChecked(); return; }
                int ci = RowAt(e.Y);
                if (ci >= 0)
                {
                    SelectedIndex = ci;
                    ToggleChecked(ci);
                    return;
                }
            }
            int idx = RowAt(e.Y);
            if (idx >= 0) SelectedIndex = idx;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!NeedsScroll) return;
        _wheelRemainder += e.Delta;
        int notches = _wheelRemainder / 120;
        if (notches == 0) return;
        _wheelRemainder -= notches * 120;
        _scrollY -= notches * RowHeight * 3;
        ClampScroll();
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        _focused = true;
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _focused = false;
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (key is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown)
            return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_items.Count == 0) return;
        int page = Math.Max(1, (Height - HeaderHeight) / RowHeight - 1);
        switch (e.KeyCode)
        {
            case Keys.Down:
                SelectedIndex = _selected < 0 ? 0 : Math.Min(_items.Count - 1, _selected + 1);
                e.Handled = true;
                break;
            case Keys.Up:
                SelectedIndex = _selected <= 0 ? 0 : _selected - 1;
                e.Handled = true;
                break;
            case Keys.PageDown:
                SelectedIndex = Math.Min(_items.Count - 1, Math.Max(0, _selected) + page);
                e.Handled = true;
                break;
            case Keys.PageUp:
                SelectedIndex = Math.Max(0, Math.Max(0, _selected) - page);
                e.Handled = true;
                break;
            case Keys.Home:
                SelectedIndex = 0;
                e.Handled = true;
                break;
            case Keys.End:
                SelectedIndex = _items.Count - 1;
                e.Handled = true;
                break;
            case Keys.Space:
                if (Checkboxes && _selected >= 0)
                {
                    ToggleChecked(_selected);
                    e.Handled = true;
                }
                break;
        }
    }

    private static TextFormatFlags AlignFlags(HorizontalAlignment align) => align switch
    {
        HorizontalAlignment.Right => TextFormatFlags.Right,
        HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
        _ => TextFormatFlags.Left
    };

    private static Rectangle TextRect(Rectangle cell, HorizontalAlignment align)
    {
        const int pad = 12;
        return align switch
        {
            HorizontalAlignment.Right => new Rectangle(cell.X, cell.Y, Math.Max(1, cell.Width - pad), cell.Height),
            HorizontalAlignment.Center => new Rectangle(cell.X + 4, cell.Y, Math.Max(1, cell.Width - 8), cell.Height),
            _ => new Rectangle(cell.X + pad, cell.Y, Math.Max(1, cell.Width - pad - 6), cell.Height)
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Panel);
        if (Width <= 0 || Height <= 0) return;

        ClampScroll();
        int cw = ContentWidth;
        int n = _columns.Count;
        int total = 0;
        for (int i = 0; i < n; i++) total += _columns[i].Width;

        int[] xs = new int[n];
        int[] ws = new int[n];
        int x = 0;
        for (int i = 0; i < n; i++)
        {
            xs[i] = x;
            ws[i] = i == n - 1 ? _columns[i].Width + Math.Max(0, cw - total) : _columns[i].Width;
            x += ws[i];
        }

        // En-tetes
        using (var hb = new SolidBrush(Theme.Header)) g.FillRectangle(hb, 0, 0, Width, HeaderHeight);
        using (var line = new Pen(Theme.Border)) g.DrawLine(line, 0, HeaderHeight - 1, Width, HeaderHeight - 1);
        if (Checkboxes)
        {
            int checkedNow = CheckedRows.Count;
            DrawCheckbox(g, new Rectangle(CheckboxLeft, (HeaderHeight - 16) / 2, 16, 16), _items.Count > 0 && checkedNow == _items.Count, checkedNow > 0 && checkedNow < _items.Count);
        }
        using (var hf = new Font(Font, FontStyle.Bold))
        {
            for (int i = 0; i < n; i++)
            {
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                            TextFormatFlags.SingleLine | AlignFlags(_columns[i].Align);
                int shift = Checkboxes && i == 0 ? CheckboxWidth : 0;
                var tr = TextRect(new Rectangle(xs[i] + shift, 0, Math.Max(1, ws[i] - shift), HeaderHeight - 1), _columns[i].Align);
                TextRenderer.DrawText(g, _columns[i].Text, hf, tr, Theme.Muted, flags);
            }
        }

        // Lignes
        int viewTop = HeaderHeight;
        int viewH = Math.Max(0, Height - viewTop);
        using (var clipPath = new Region(new Rectangle(0, viewTop, Width, viewH)))
        {
            var saved = g.Save();
            g.SetClip(clipPath, CombineMode.Intersect);
            int first = _scrollY / RowHeight;
            for (int i = first; i < _items.Count; i++)
            {
                int y = viewTop + i * RowHeight - _scrollY;
                if (y >= Height) break;
                if (y + RowHeight <= viewTop) continue;

                bool sel = i == _selected, hov = i == _hover;
                Color back = sel ? Theme.Selection
                    : hov ? Color.FromArgb(39, 44, 54)
                    : (i % 2 == 1 ? Color.FromArgb(32, 36, 44) : Theme.Panel);
                using (var rb = new SolidBrush(back)) g.FillRectangle(rb, 0, y, cw, RowHeight);
                if (sel)
                {
                    using var bar = new SolidBrush(Theme.Banana);
                    g.FillRectangle(bar, 0, y, 3, RowHeight);
                }

                var row = _items[i];
                if (Checkboxes)
                    DrawCheckbox(g, new Rectangle(CheckboxLeft, y + (RowHeight - 16) / 2, 16, 16), row.Checked, false);
                for (int c = 0; c < n; c++)
                {
                    if (c >= row.Cells.Length) continue;
                    string text = row.Cells[c];
                    if (text.Length == 0) continue;
                    var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                                TextFormatFlags.SingleLine | AlignFlags(_columns[c].Align);
                    var fore = c == 0
                        ? (sel ? Theme.Text : Color.FromArgb(232, 236, 243))
                        : (sel ? Theme.SoftText : Color.FromArgb(174, 184, 200));
                    int shift = Checkboxes && c == 0 ? CheckboxWidth : 0;
                    TextRenderer.DrawText(g, text, Font, TextRect(new Rectangle(xs[c] + shift, y, Math.Max(1, ws[c] - shift), RowHeight), _columns[c].Align), fore, flags);
                }
            }
            g.Restore(saved);
        }

        // Etat vide
        if (_items.Count == 0 && EmptyText.Length > 0)
        {
            TextRenderer.DrawText(g, EmptyText, Font, new Rectangle(16, viewTop, Math.Max(10, cw - 32), viewH), Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        // Barre de defilement verticale
        if (NeedsScroll && viewH > 20)
        {
            int trackTop = viewTop + 4, trackH = Math.Max(10, viewH - 8);
            using (var tp = Theme.Round(new RectangleF(Width - 10, trackTop, 5, trackH), 2.5f))
            using (var tb = new SolidBrush(Color.FromArgb(27, 31, 38)))
                g.FillPath(tb, tp);

            int content = _items.Count * RowHeight;
            int thumbH = Math.Max(30, (int)(trackH * (double)viewH / content));
            thumbH = Math.Min(trackH, thumbH);
            int maxS = MaxScroll;
            int thumbTop = trackTop + (int)((trackH - thumbH) * (maxS == 0 ? 0 : (double)_scrollY / maxS));
            using var thp = Theme.Round(new RectangleF(Width - 10, thumbTop, 5, thumbH), 2.5f);
            using var thb = new SolidBrush(_focused ? Color.FromArgb(122, 132, 152) : Color.FromArgb(86, 96, 114));
            g.FillPath(thb, thp);
        }

        // Contour de focus discret
        if (_focused)
        {
            using var fp = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10f);
            using var pen = new Pen(Color.FromArgb(92, 84, 50), 1f);
            g.DrawPath(pen, fp);
        }
    }

    private static void DrawCheckbox(Graphics g, Rectangle box, bool isChecked, bool partial)
    {
        using var path = Theme.Round(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), 4f);
        using (var fill = new SolidBrush(isChecked || partial ? Theme.Banana : Theme.Input)) g.FillPath(fill, path);
        using (var pen = new Pen(isChecked || partial ? Theme.Banana : Color.FromArgb(84, 95, 116), 1f)) g.DrawPath(pen, path);
        if (isChecked)
        {
            using var check = new Pen(Color.FromArgb(28, 24, 12), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(check, new[] { new PointF(box.X + 3.8f, box.Y + 8.2f), new PointF(box.X + 6.8f, box.Y + 11.2f), new PointF(box.X + 12.2f, box.Y + 4.9f) });
        }
        else if (partial)
        {
            using var dash = new Pen(Color.FromArgb(28, 24, 12), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(dash, box.X + 4.5f, box.Y + 8f, box.X + 11.5f, box.Y + 8f);
        }
    }
}

/// <summary>Selecteur sombre (remplace ComboBox) avec liste deroulante dessinee.</summary>
public sealed class KiwiDropDown : Control
{
    private readonly ItemCollection _items;
    private int _selected = -1;
    private bool _hover, _focused, _open;
    private DateTime _closedAt = DateTime.MinValue;
    private ToolStripDropDown? _popup;

    public KiwiDropDown()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        _items = new ItemCollection(OnItemsChanged);
        Font = new Font("Segoe UI", 9.5f);
        Height = 32;
        TabStop = true;
        Cursor = Cursors.Hand;
        BackColor = Theme.Input;
        ForeColor = Theme.Text;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public ItemCollection Items => _items;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            int idx = value < -1 || value >= _items.Count ? -1 : value;
            if (idx == _selected) return;
            _selected = idx;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? SelectedItem
    {
        get => _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;
        set => SelectedIndex = _items.IndexOf(value);
    }

    public event EventHandler? SelectedIndexChanged;

    public sealed class ItemCollection
    {
        private readonly List<object> _list = new();
        private readonly Action _changed;

        internal ItemCollection(Action changed) { _changed = changed; }

        public int Count => _list.Count;
        public object this[int index] => _list[index];
        public void Add(object item) { _list.Add(item); _changed(); }
        public void AddRange(object[] items) { _list.AddRange(items); _changed(); }
        public void Clear() { if (_list.Count == 0) return; _list.Clear(); _changed(); }
        public int IndexOf(object? item) => item == null ? -1 : _list.IndexOf(item);
    }

    private void OnItemsChanged()
    {
        if (_selected >= _items.Count) _selected = -1;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Enabled) return;
        Focus();
        if (_popup == null && (DateTime.UtcNow - _closedAt).TotalMilliseconds > 180) OpenPopup();
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _focused = true; Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); _focused = false; Invalidate(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled) return;
        switch (e.KeyCode)
        {
            case Keys.Down:
                if (_selected < _items.Count - 1) SelectedIndex = _selected + 1;
                e.Handled = true;
                break;
            case Keys.Up:
                if (_selected > 0) SelectedIndex = _selected - 1;
                e.Handled = true;
                break;
            case Keys.Space:
            case Keys.Enter:
            case Keys.F4:
                OpenPopup();
                e.Handled = true;
                break;
        }
    }

    private static TextFormatFlags AlignFlags(HorizontalAlignment align) => align switch
    {
        HorizontalAlignment.Right => TextFormatFlags.Right,
        HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
        _ => TextFormatFlags.Left
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Background);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(rect, 8f);
        using (var b = new SolidBrush(_hover || _open ? Color.FromArgb(39, 44, 53) : Theme.Input)) g.FillPath(b, path);
        var border = _open || _focused ? Color.FromArgb(104, 96, 62) : _hover ? Color.FromArgb(72, 80, 98) : Theme.Border;
        using (var p = new Pen(border, 1f)) g.DrawPath(p, path);

        var item = SelectedItem;
        string text = item?.ToString() ?? "";
        var fore = item == null ? Theme.Muted : Theme.Text;
        var tr = new Rectangle(12, 0, Math.Max(4, Width - 40), Height);
        TextRenderer.DrawText(g, text, Font, tr, fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        using var pen = new Pen(Theme.Muted, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float cx = Width - 19, cy = Height / 2f;
        g.DrawLines(pen, new[] { new PointF(cx - 5, cy - 2.5f), new PointF(cx, cy + 2.5f), new PointF(cx + 5, cy - 2.5f) });
    }

    private void OpenPopup()
    {
        if (!Enabled || _items.Count == 0 || _popup != null) return;

        int visible = Math.Min(_items.Count, 8);
        int w = Math.Max(Width, 130);
        int h = visible * 34 + 8;

        var host = new PopupList(_items, _selected, Font,
            i => { var d = _popup; _popup = null; _closedAt = DateTime.UtcNow; _open = false; try { d?.Close(); } catch { } if (i >= 0 && i < _items.Count) SelectedIndex = i; Invalidate(); },
            () => { var d = _popup; _popup = null; _closedAt = DateTime.UtcNow; _open = false; try { d?.Close(); } catch { } Invalidate(); });
        host.Size = new Size(w - 2, h - 2);

        var drop = new ToolStripDropDown
        {
            Margin = Padding.Empty,
            AutoClose = true,
            AutoSize = false,
            DropShadowEnabled = false,
            BackColor = Theme.Border,
            TabStop = false,
            Padding = new Padding(1)
        };
        var hostItem = new ToolStripControlHost(host)
        {
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            AutoSize = false,
            Size = host.Size
        };
        drop.Items.Add(hostItem);
        drop.Size = new Size(w, h);
        drop.Closed += (_, _) =>
        {
            if (ReferenceEquals(_popup, drop)) _popup = null;
            _closedAt = DateTime.UtcNow;
            _open = false;
            Invalidate();
        };

        _popup = drop;
        _open = true;
        Invalidate();
        drop.Show(this, new Point(-1, Height + 2));
        host.Focus();
    }

    private sealed class PopupList : Control
    {
        private readonly ItemCollection _items;
        private readonly Font _font;
        private readonly Action<int> _pick;
        private readonly Action _cancel;
        private int _hover, _first;

        public PopupList(ItemCollection items, int selected, Font font, Action<int> pick, Action cancel)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            _items = items;
            _font = font;
            _pick = pick;
            _cancel = cancel;
            _hover = selected;
            TabStop = true;
            BackColor = Theme.Panel;
        }

        private int IndexAt(int y)
        {
            int rel = y - 4;
            if (rel < 0) return -1;
            int idx = _first + rel / 34;
            return idx >= 0 && idx < _items.Count ? idx : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = IndexAt(e.Y);
            if (idx >= 0 && idx != _hover)
            {
                _hover = idx;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = IndexAt(e.Y);
            if (idx >= 0) _pick(idx);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Escape:
                    _cancel();
                    e.Handled = true;
                    break;
                case Keys.Up:
                    if (_hover > 0) { _hover--; Invalidate(); }
                    e.Handled = true;
                    break;
                case Keys.Down:
                    if (_hover < _items.Count - 1) { _hover++; Invalidate(); }
                    e.Handled = true;
                    break;
                case Keys.Enter:
                case Keys.Space:
                    if (_hover >= 0) _pick(_hover);
                    e.Handled = true;
                    break;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Panel);

            int visible = Math.Max(1, Math.Min(_items.Count, (int)Math.Round((Height - 8) / 34.0)));
            int first = _hover < 0 ? 0 : Math.Max(0, Math.Min(_items.Count - visible, _hover - visible + 1));
            _first = first;

            for (int r = 0; r < visible; r++)
            {
                int idx = first + r;
                if (idx >= _items.Count) break;
                var row = new Rectangle(4, 4 + r * 34, Width - 8, 34);
                bool hov = idx == _hover;
                if (hov)
                {
                    using var path = Theme.Round(row, 7f);
                    using var sb = new SolidBrush(Theme.PanelHi);
                    g.FillPath(sb, path);
                    using var bar = new SolidBrush(Theme.Banana);
                    g.FillRectangle(bar, 8, row.Y + 7, 3, row.Height - 14);
                }
                var tr = new Rectangle(row.X + 20, row.Y, row.Width - 28, row.Height);
                TextRenderer.DrawText(g, _items[idx]?.ToString() ?? "", _font, tr, hov ? Theme.Text : Theme.SoftText,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }
}

/// <summary>Panneau arrondi avec titre optionnel.</summary>
public class Card : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string Title { get; set; } = "";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string Subtitle { get; set; } = "";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int Radius { get; set; } = 14;

    public Card()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(rect, Radius);
        using var b = new SolidBrush(Theme.Panel);
        g.FillPath(b, path);
        using var p = new Pen(Theme.Border, 1f);
        g.DrawPath(p, path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Title.Length == 0) return;

        using var f = new Font("Segoe UI Semibold", 11f);
        TextRenderer.DrawText(e.Graphics, Title, f, new Rectangle(20, 12, Width - 40, 24), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        if (Subtitle.Length > 0)
        {
            using var sf = new Font("Segoe UI", 8.5f);
            var w = TextRenderer.MeasureText(e.Graphics, Title, f).Width;
            TextRenderer.DrawText(e.Graphics, Subtitle, sf, new Rectangle(28 + w, 15, Math.Max(10, Width - 48 - w), 20), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }
}

/// <summary>Panneau mascotte : image de la mascotte + titre + message (vertical si etroit, horizontal sinon).</summary>
public sealed class MascotPanel : Control
{
    private Image? _pose;
    public string Title { get; private set; } = "";
    public string Message { get; private set; } = "";

    public MascotPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        _pose = Mascot.Get(MascotPose.Thinking);
    }

    public void SetPose(MascotPose pose, string? message = null, string? title = null)
    {
        _pose = Mascot.Get(pose);
        if (message != null) Message = message;
        if (title != null) Title = title;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Background);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.Round(rect, 16f))
        {
            using var b = new SolidBrush(Theme.Panel);
            g.FillPath(b, path);
            using var p = new Pen(Theme.Border, 1f);
            g.DrawPath(p, path);
        }

        bool wide = Width >= 440;
        if (wide)
        {
            int size = Math.Max(64, Math.Min(Height - 36, 280));
            int ix = 26, iy = (Height - size) / 2;
            if (_pose != null) g.DrawImage(_pose, new Rectangle(ix, iy, size, size));

            int tx = ix + size + 26;
            int tw = Math.Max(60, Width - tx - 26);
            using var tf = new Font("Segoe UI Semibold", 14f);
            using var mf = new Font("Segoe UI", 10f);
            var mflags = TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPrefix;
            var mh = Message.Length == 0 ? 0 : TextRenderer.MeasureText(g, Message, mf, new Size(tw, 1000), mflags).Height;
            int titleH = Title.Length == 0 ? 0 : 34;
            int total = titleH + (titleH > 0 && mh > 0 ? 10 : 0) + mh;
            int ty = Math.Max(16, (Height - total) / 2);
            if (titleH > 0)
            {
                TextRenderer.DrawText(g, Title, tf, new Rectangle(tx, ty, tw, titleH), Theme.Banana,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                ty += titleH + 10;
            }
            if (mh > 0)
                TextRenderer.DrawText(g, Message, mf, new Rectangle(tx, ty, tw, mh + 8), Theme.Muted, mflags);
        }
        else
        {
            using var tf = new Font("Segoe UI Semibold", 11.5f);
            using var mf = new Font("Segoe UI", 9.5f);
            int tw = Math.Max(60, Width - 36);
            var mflags = TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix;
            int mh = Message.Length == 0 ? 0 : TextRenderer.MeasureText(g, Message, mf, new Size(tw, 1000), mflags).Height;
            int titleH = Title.Length == 0 ? 0 : 26;
            int maxImg = Math.Min(Width - 48, 230);
            int size = Math.Max(56, Math.Min(maxImg, Height - 36 - titleH - (titleH > 0 && mh > 0 ? 4 : 0) - mh));
            int total = size + 8 + titleH + (titleH > 0 && mh > 0 ? 4 : 0) + mh;
            int y = Math.Max(12, (Height - total) / 2);
            int ix = (Width - size) / 2;
            if (_pose != null) g.DrawImage(_pose, new Rectangle(ix, y, size, size));
            y += size + 8;
            if (titleH > 0)
            {
                TextRenderer.DrawText(g, Title, tf, new Rectangle(12, y, Width - 24, titleH), Theme.Banana,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                y += titleH + 4;
            }
            if (mh > 0)
                TextRenderer.DrawText(g, Message, mf, new Rectangle((Width - tw) / 2, y, tw, mh + 8), Theme.Muted, mflags);
        }
    }
}

/// <summary>Petite pastille arrondie (profil actif + jeu) dans l'en-tete.</summary>
public sealed class Pill : Control
{
    private string _text = "";

    public Pill()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Font = new Font("Segoe UI Semibold", 9f);
        Height = 30;
        Width = 10;
        TabStop = false;
    }

    [AllowNull]
    public override string Text
    {
        get => _text;
        set
        {
            _text = value ?? "";
            int w = TextRenderer.MeasureText(_text, Font).Width + 44;
            Size = new Size(w, Height);
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Background);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, Height / 2f);
        using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, path);
        using (var p = new Pen(Theme.Border, 1f)) g.DrawPath(p, path);
        using (var dot = new SolidBrush(Theme.Success)) g.FillEllipse(dot, 14, Height / 2f - 4, 8, 8);
        TextRenderer.DrawText(g, _text, Font, new Rectangle(28, 0, Width - 38, Height), Theme.SoftText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Bouton de navigation de la barre laterale (icone mascotte + libelle).</summary>
public sealed class NavButton : Control
{
    private bool _hover;
    private readonly Image? _icon;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool Active { get; set; }

    public NavButton(string text, Image? icon)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Text = text;
        _icon = icon;
        Height = 44;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI Semibold", 10f);
        BackColor = Theme.Sidebar;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Sidebar);

        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        if (Active || _hover)
        {
            using var path = Theme.Round(r, 10f);
            using var b = new SolidBrush(Active ? Theme.PanelHi : Color.FromArgb(24, 27, 33));
            g.FillPath(b, path);
            if (Active)
            {
                using var p = new Pen(Color.FromArgb(58, 65, 80), 1f);
                g.DrawPath(p, path);
                using var bar = new SolidBrush(Theme.Banana);
                using var barPath = Theme.Round(new RectangleF(0f, 11f, 4f, Height - 22f), 2f);
                g.FillPath(bar, barPath);
            }
        }

        if (_icon != null) g.DrawImage(_icon, new Rectangle(14, (Height - 26) / 2, 26, 26));

        var fore = Active ? Theme.Text : _hover ? Theme.SoftText : Color.FromArgb(186, 195, 210);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(52, 0, Width - 60, Height), fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}
