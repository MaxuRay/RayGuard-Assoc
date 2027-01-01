// MaDisX 睿存 · 家族共享控件（分组框 / 关于卡片 / 家族卡片 / 侧栏）

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

internal static class RayDisplay
{
    // Keep persistence keys and executable names separate from visible product names.
    internal static string Name(string key)
    {
        switch (key)
        {
            case "RaySync":
            case "MaSynX Quark Edition": return "RayOrder";
            case "MaSynX": return "RayOrder";
            case "RayGuard-Assoc": return "RayGuard";
            case "MaDisX": return "RayDisk";
            case "MaDesK": return "RayPort";
            case "Ma Software Family": return "OneRay";
            case "RayOne": case "MaFamily": return "OneRay";
            default: return key;
        }
    }
    internal static string ProductMark(string name, string fallback)
    {
        switch (name)
        {
            case "RayOne": case "OneRay": return "R";
            case "RayOrder": return "RO";
            case "RayDisk": return "RD";
            case "RayGuard": return "RG";
            case "RayPort": return "RP";
            default: return fallback;
        }
    }

    internal static string SidebarLabel(string label)
    {
        switch (label)
        {
            case "RaySync": return "RayOrder";
            case "RaySync 睿镜":
            case "MaSynX 睿镜-夸克版":
            case "MaSynX Quark Edition 睿镜-夸克版":
            case "MaSynX 睿镜":
            case "MaSynX 睿序": return "RayOrder 睿序";
            case "MaDisX 睿存": return "RayDisk 睿存";
            case "RayGuard-Assoc 睿管": return "RayGuard 睿管";
            case "MaFamily 睿族":
            case "RayOne 睿": case "Ma Software Family 睿族": return "OneRay 睿";
            case "RayOne": return "OneRay";
            case "插件管理": return "工作区管理";
            case "MaDesK 睿港":
            case "MaDesK 睿桌": return "RayPort 睿港";
            default: return label;
        }
    }
}

public class DSHGroupBox : GroupBox
{
    public DSHGroupBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using (SolidBrush bg = new SolidBrush(BackColor))
            g.FillRectangle(bg, ClientRectangle);
        if (Width <= 4 || Height <= 4) return;

        using (GraphicsPath path = Round(new Rectangle(0, 0, Width - 1, Height - 1), 10))
        using (Pen border = new Pen(ThemeManager.Border))
            g.DrawPath(border, path);

        int titleHeight = Math.Min(Height - 4, Math.Max(22, Font.Height + 5));
        int center = 3 + titleHeight / 2;
        if (!ThemeManager.Refined) using (SolidBrush accent = new SolidBrush(ThemeManager.Accent))
            g.FillPolygon(accent, new Point[] { new Point(15, center - 3), new Point(18, center),
                new Point(15, center + 3), new Point(12, center) });
        Rectangle titleRect = new Rectangle(ThemeManager.Refined ? 14 : 24, 3, Math.Max(0, Width - 36), titleHeight);
        using (Font f = new Font(Font, FontStyle.Bold))
            TextRenderer.DrawText(g, Text, f, titleRect, ThemeManager.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private static GraphicsPath Round(Rectangle r, int radius)
    {
        GraphicsPath p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
public class AboutModel
{
    public string TechName = "";
    public string ChineseName = "";
    public string Code = "";
    public string Version = "";
    public string Build = "";
    public string Tagline = "";
    public string Description = "";
    public string[] Features = new string[0];
    public string[] Runtime = new string[0];
    public string[] DataPaths = new string[0];
    public string[] Family = new string[0];
    public string Copyright = "RayGuard Assoc · 独立版";
    public Image Icon;
    public Action OpenFolder;
    public Action OpenChangelog;
    public Action ExtraAction;
    public string ExtraText = "";
}

public static class AboutKit
{
    public static Control Build(AboutModel m)
    {
        Panel root = new Panel();
        root.Dock = DockStyle.Fill;
        root.AutoScroll = true;
        root.BackColor = ThemeManager.FormBack;
        root.Padding = new Padding(24);

        TableLayoutPanel stack = new TableLayoutPanel();
        stack.Dock = DockStyle.Top;
        stack.AutoSize = true;
        stack.ColumnCount = 1;
        stack.RowCount = 0;
        stack.BackColor = ThemeManager.FormBack;
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.Controls.Add(stack);

        Panel hero = BuildHero(m);
        AddToStack(stack, hero);

        AddCard(stack, "产品信息", new string[] {
            "独立版 · 本地运行",
            "英文名称：" + m.TechName,
            "中文名：" + m.ChineseName,
            "家族代号：" + m.Code,
            "版本：v" + m.Version + "（build " + m.Build + "）",
            "版本系列 · "+EditionStatus
        });
        AddCard(stack, "产品简介", new string[] { m.Description });
        AddListCard(stack, "核心能力", m.Features);
        AddListCard(stack, "运行环境", m.Runtime);
        AddListCard(stack, "数据与隐私", m.DataPaths);
        if(m.Family!=null && m.Family.Length!=0) AddCard(stack, "家族产品", m.Family);
        if (!string.IsNullOrEmpty(m.Description))
            AddCard(stack, "支持与反馈", new string[0]);

        AboutCard actions = FindLastCard(stack, "支持与反馈");
        if (actions != null)
        {
            actions.Body.WrapContents = true;
            actions.Body.FlowDirection = FlowDirection.LeftToRight;
            AddAction(actions.Body, "打开程序目录", m.OpenFolder);
            AddAction(actions.Body, "查看升级日志", m.OpenChangelog);
            string info = m.TechName + " " + m.ChineseName + " v" + m.Version + " (build " + m.Build + ")  [" + m.Code + "]";
            AddAction(actions.Body, "复制版本信息", delegate { Clipboard.SetText(info); });
            if (m.ExtraAction != null && !string.IsNullOrEmpty(m.ExtraText))
                AddAction(actions.Body, m.ExtraText, m.ExtraAction);
        }

        Label copyright = new Label();
        copyright.Text = m.Copyright;
        copyright.AutoSize = true;
        copyright.MaximumSize = new Size(560, 0);
        copyright.ForeColor = ThemeManager.SubText;
        copyright.Margin = new Padding(4, 6, 4, 4);
        AddToStack(stack, copyright);

        // DockStyle.Top supplies the live viewport width, including its scrollbar.
        return root;
    }

    internal const string EditionZh="2027 元旦 · OneRay Series 首发纪念版";
    internal const string EditionEn="OneRay Series · New Year’s Day 2027 · Commemorative Launch Edition";
    internal const string EditionStatus="OneRay Series · 纪念版";

    private static Label DetailLine(string name,string text,bool accent)
    {
        return new Label {
            Name=name, AccessibleName=text, AccessibleRole=AccessibleRole.StaticText,
            Text=text, UseMnemonic=false, AutoSize=true, AutoEllipsis=false,
            Tag=accent?"theme-accent":"theme-muted",
            Font=accent ? new Font("Microsoft YaHei UI",10F,FontStyle.Bold) : new Font("Segoe UI",9F),
            ForeColor=accent?ThemeManager.Accent:ThemeManager.SubText
        };
    }

    internal static Panel BuildHero(AboutModel m)
    {
        Panel hero = new Panel();
        hero.Size = new Size(620, 180);
        hero.Dock = DockStyle.Fill;
        hero.Margin = new Padding(0, 0, 0, 12);
        hero.BackColor = ThemeManager.FormBack;

        int tx = 0;
        if (m.Icon != null)
        {
            PictureBox pic = new PictureBox();
            pic.Image = m.Icon;
            pic.AccessibleName=m.TechName+" "+m.ChineseName;
            pic.AccessibleRole=AccessibleRole.Graphic;
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.Location = new Point(2, 8);
            pic.Size = new Size(68, 68);
            hero.Controls.Add(pic);
            tx = 86;
        }

        Label title = new Label();
        title.Text = m.TechName + " " + m.ChineseName;
        title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
        title.AutoSize = true;
        title.Location = new Point(tx, 0);
        hero.Controls.Add(title);

        title.Name="ProductTitle";
        var sub=DetailLine("ApplicationVersion","v"+m.Version+"  ·  build "+m.Build,false);
        var state=DetailLine("EditionState",EditionStatus,false);
        state.Font=hero.Font;
        var zh=DetailLine("EditionZh",EditionZh,true);
        var en=DetailLine("EditionEn",EditionEn,false);
        var tag=DetailLine("AboutTagline",m.Tagline,false);
        tag.Font=hero.Font;
        hero.Controls.AddRange(new Control[]{sub,state,zh,en,tag});
        hero.Tag="theme-rail";
        bool arranging=false;
        EventHandler reflow=delegate {
            if(arranging || hero.ClientSize.Width<=0)return;
            arranging=true;
            try{
                int pad=Math.Max(8,hero.Font.Height/2);
                int indent=tx==0?pad:hero.Controls[0].Right+pad;
                int y=pad;
                foreach(var line in new[]{title,sub,state,zh,en,tag}){
                    if(line==zh)y=Math.Max(y,tx==0?0:hero.Controls[0].Bottom)+pad;
                    if(line==tag)y+=pad/2;
                    if(line==zh && hero.ClientSize.Width-indent<en.Font.Height*30)indent=pad;
                    int room=Math.Max(12,hero.ClientSize.Width-indent-pad);
                    line.UseMnemonic=false;
                    line.MaximumSize=new Size(room,0);
                    line.Location=new Point(indent,y);
                    y+=line.GetPreferredSize(new Size(room,0)).Height+Math.Max(3,pad/3);
                }
                int height=y+pad;
                if(hero.MinimumSize.Height!=height)hero.MinimumSize=new Size(0,height);
                if(hero.Height!=height)hero.Height=height;
            }finally{arranging=false;}
        };
        hero.SizeChanged+=reflow;
        hero.FontChanged+=reflow;
        reflow(null,EventArgs.Empty);
        return hero;
    }

    private static void AddToStack(TableLayoutPanel stack, Control c)
    {
        int row = stack.RowCount;
        stack.RowCount = row + 1;
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        c.Dock = DockStyle.Fill;
        stack.Controls.Add(c, 0, row);
    }

    private static AboutCard AddCard(TableLayoutPanel stack, string title, string[] lines)
    {
        AboutCard card = new AboutCard(title, lines);
        card.Margin = new Padding(0, 0, 0, 10);
        AddToStack(stack, card);
        return card;
    }

    private static void AddListCard(TableLayoutPanel stack, string title, string[] items)
    {
        List<string> lines = new List<string>();
        if (items != null)
        {
            foreach (string s in items) lines.Add("·  " + s);
        }
        AddCard(stack, title, lines.ToArray());
    }

    private static AboutCard FindLastCard(TableLayoutPanel stack, string title)
    {
        for (int i = stack.Controls.Count - 1; i >= 0; i--)
        {
            AboutCard c = stack.Controls[i] as AboutCard;
            if (c != null && c.Title == title) return c;
        }
        return null;
    }

    private static void AddAction(FlowLayoutPanel host, string text, Action action)
    {
        if (action == null) return;
        Button b = new Button();
        b.Text = text;
        b.AutoSize = true;
        b.Padding = new Padding(12, 4, 12, 4);
        b.Margin = new Padding(0, 0, 8, 8);
        b.Click += delegate { action(); };
        host.Controls.Add(b);
        ThemeManager.AttachButton(b);
    }
}

public class AboutCard : Panel, IThemeAware
{
    private readonly string titleText;
    private readonly Button header;
    private readonly FlowLayoutPanel body;
    private readonly List<Label> rows = new List<Label>();
    private bool expanded = true;
    private bool laying;
    private const int HeadHeight = 34;
    private const int SidePad = 16;

    public string Title { get { return titleText; } }
    public FlowLayoutPanel Body { get { return body; } }

    private Color CardBack { get { return ThemeManager.Surface; } }
    private Color HeaderBack { get { return ThemeManager.SurfaceAlt; } }
    private Color CardBorder { get { return ThemeManager.Border; } }

    public AboutCard(string title, string[] lines)
    {
        titleText = title;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        BackColor = CardBack;
        Padding = new Padding(4, 0, 4, 4);
        Height = HeadHeight;

        body = new FlowLayoutPanel();
        body.Dock = DockStyle.None;
        body.AutoSize = false;
        body.AutoScroll = false;
        body.FlowDirection = FlowDirection.TopDown;
        body.WrapContents = false;
        body.Padding = new Padding(0);
        body.BackColor = CardBack;
        if (lines != null)
        {
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line)) continue;
                Label row = new Label();
                row.Text = line;
                row.AutoSize = false; row.UseMnemonic = false;
                row.Font = new Font("Microsoft YaHei UI", 9F);
                row.ForeColor = ThemeManager.Text;
                row.BackColor = CardBack;
                row.Margin = new Padding(0, 0, 0, 4);
                rows.Add(row);
                body.Controls.Add(row);
            }
        }

        header = new Button();
        header.Text = "▾  " + title; header.UseMnemonic = false;
        header.Dock = DockStyle.Top;
        header.Height = HeadHeight;
        header.AutoSize = false;
        header.TextAlign = ContentAlignment.MiddleLeft;
        header.Padding = new Padding(12, 0, 12, 0);
        header.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        header.ForeColor = ThemeManager.Accent;
        header.BackColor = HeaderBack;
        header.Cursor = Cursors.Hand;
        header.AccessibleName = title;
        header.AccessibleDescription = "已展开";
        ThemeManager.AttachButton(header);
        header.Click += delegate
        {
            expanded = !expanded;
            header.AccessibleDescription = expanded ? "已展开" : "已折叠";
            header.Text = (expanded ? "▾  " : "▸  ") + titleText;
            Relayout();
        };

        body.ControlAdded += delegate { Relayout(); };
        Controls.Add(body);
        Controls.Add(header);
        Relayout();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!laying) Relayout();
    }

    // 行宽跟随实际可用宽度，卡高随内容（不再按固定 560px 折行留白）
    private void Relayout()
    {
        if (laying || body == null || header == null) return;
        laying = true;
        try
        {
            int avail = Math.Max(1, ClientSize.Width - Padding.Horizontal - SidePad * 2);
            int headWidth = Math.Max(1, ClientSize.Width - Padding.Horizontal);
            int headHeight = Math.Max(HeadHeight, TextRenderer.MeasureText(header.Text, header.Font, new Size(Math.Max(1, headWidth - header.Padding.Horizontal), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 10);
            header.Height = headHeight;
            int y = 0;
            foreach (Label row in rows)
            {
                row.Width = avail;
                Size sz = TextRenderer.MeasureText(row.Text, row.Font,
                    new Size(avail, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
                row.Height = Math.Max(18, sz.Height + 4);
                row.Location = new Point(0, y);
                y += row.Height + row.Margin.Bottom;
            }
            if (body.FlowDirection == FlowDirection.LeftToRight)
            {
                // Native flow uses each button's preferred size; constrain to the available line.
                foreach (Control action in body.Controls) action.MaximumSize = new Size(Math.Max(1, avail - action.Margin.Horizontal), 0);
                y = body.GetPreferredSize(new Size(avail, 0)).Height;
            }
            body.Location = new Point(Padding.Left + SidePad, Padding.Top + headHeight + 6);
            body.Size = new Size(avail, Math.Max(0, y + 2));
            Height = expanded ? (headHeight + 6 + body.Height + Padding.Bottom + 6) : (headHeight + Padding.Vertical);
            body.Visible = expanded;
            Invalidate();
        }
        finally { laying = false; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Rectangle r = ClientRectangle;
        r.Width -= 1; r.Height -= 1;
        if (r.Width > 2 && r.Height > 2)
            using (Pen p = new Pen(CardBorder)) e.Graphics.DrawRectangle(p, r);
    }

    public void ApplyTheme(bool dark)
    {
        BackColor = CardBack;
        ThemeManager.AttachButton(header);
        foreach (Control c in body.Controls) if (c is Button) ThemeManager.AttachButton((Button)c);
        body.BackColor = CardBack;
        foreach (Label row in rows)
        {
            row.ForeColor = ThemeManager.Text;
            row.BackColor = CardBack;
        }
        Relayout();
        Invalidate();
    }
}


public class FamilyCardParts
{
    public Panel Root;
    public PictureBox Icon;
    public Label Name;
    public Label Description;
    public Label Version;
    public Label Usage;
    public Button Open;
}

public static class FamilyCardKit
{
    public static FamilyCardParts Create(string name, string versionText, string usageText,
        string buttonText, Image icon, EventHandler open)
    {
        return Create(name, versionText, usageText, "", buttonText, icon, open);
    }

    public static FamilyCardParts Create(string name, string versionText, string usageText,
        string description, string buttonText, Image icon, EventHandler open)
    {
        FamilyCardParts parts = new FamilyCardParts();

        Panel card = new Panel();
        card.Dock = DockStyle.Fill;
        card.BackColor = ThemeManager.Surface;
        card.Tag = "theme-card";
        card.Margin = new Padding(0, 0, 0, 4);
        parts.Root = card;

        PictureBox pic = new PictureBox();
        pic.Location = new Point(20, 20);
        pic.Size = new Size(88, 88);
        pic.SizeMode = PictureBoxSizeMode.Zoom;
        pic.Image = icon;
        card.Controls.Add(pic);
        parts.Icon = pic;

        Label nameLabel = new Label();
        nameLabel.Text = name;
        nameLabel.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
        nameLabel.AutoSize = true;
        nameLabel.Location = new Point(126, description.Length > 0 ? 16 : 20);
        card.Controls.Add(nameLabel);
        parts.Name = nameLabel;

        int lineY = description.Length > 0 ? 72 : 52;
        if (description.Length > 0)
        {
            Label desc = new Label();
            desc.Text = description;
            desc.AutoSize = false;
            desc.Size = new Size(480, 20);
            desc.Location = new Point(128, 46);
            desc.Tag = "theme-muted";
            desc.ForeColor = ThemeManager.SubText;
            card.Controls.Add(desc);
            parts.Description = desc;
            lineY = 72;
        }

        Label ver = new Label();
        ver.Text = versionText;
        ver.AutoSize = false;
        ver.Size = new Size(480, 22);
        ver.Location = new Point(128, lineY);
        ver.Tag = "theme-muted";
        ver.ForeColor = ThemeManager.SubText;
        card.Controls.Add(ver);
        parts.Version = ver;

        Label usage = new Label();
        usage.Text = usageText;
        usage.AutoSize = false;
        usage.Size = new Size(480, 24);
        usage.Location = new Point(128, lineY + 28);
        usage.ForeColor = ThemeManager.Accent;
        card.Controls.Add(usage);
        parts.Usage = usage;

        Panel host = new Panel();
        host.Dock = DockStyle.Right;
        host.Width = 170;
        card.Controls.Add(host);

        Button button = new Button();
        button.Text = buttonText;
        button.Size = new Size(132, 38);
        button.Location = new Point(16, 49);
        button.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        button.Click += open;
        host.Controls.Add(button);
        parts.Open = button;

        return parts;
    }
}
// Keep WinForms selection, keyboard shortcuts and page lifetimes while the sidebar owns the visible navigation.
public sealed class FamilyTabControl : TabControl
{
    internal bool SidebarNavigation { get; private set; }

    internal void UseSidebar()
    {
        SidebarNavigation = true;
        Appearance = TabAppearance.Normal;
        SizeMode = TabSizeMode.Fixed;
        Multiline = false;
        Padding = Point.Empty;
        ItemSize = new Size(1, 1);
        PerformLayout();
        SyncPageBounds();
        Invalidate();
    }

    // 侧栏模式隐藏了原生标签头，DisplayRectangle 等于整个客户区；
    // 窗体尺寸变化后必须把每一页重新铺满可视区，否则页面会停留在旧宽度被裁切。
    private void SyncPageBounds()
    {
        Rectangle r = ClientRectangle;
        if (r.Width <= 0 || r.Height <= 0) return;
        foreach (TabPage page in TabPages)
        {
            if (page.Bounds != r) page.Bounds = r;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (SidebarNavigation) SyncPageBounds();
    }

    public override Rectangle DisplayRectangle
    {
        get { return SidebarNavigation ? ClientRectangle : base.DisplayRectangle; }
    }
}

// The native Button retains focus, mnemonics, accessibility and drag input.
// Paint once instead of painting a system button and covering it with a second face.
internal class FamilyNavButton : Button
{
    internal bool ShowRailFocus { get { return Focused && ShowFocusCues; } }
    internal readonly string Glyph;
    internal readonly string Caption;
    internal bool HideGlyph;
    internal bool Branch;
    internal bool Expanded;
    private static readonly Font Symbols=new Font("Segoe MDL2 Assets",11f);
    internal static Font IconFont { get { return Symbols; } }
    internal FamilyNavButton(string label)
    {
        Caption=label.Trim();
        Glyph=IconFor(Caption);
        AccessibleName=Caption;
        Text=label;
        TextAlign=ContentAlignment.MiddleLeft;
        AutoEllipsis=true;
        UseMnemonic=false;
        Cursor=Cursors.Hand;
        DoubleBuffered=ResizeRedraw=true;
    }
    private static string IconFor(string label)
    {
        if(label.StartsWith("RayOrder")||label.StartsWith("MaSynX"))return "\uE895";
        if(label.StartsWith("RayDisk")||label.StartsWith("MaDisX"))return "\uEDA2";
        if(label.StartsWith("RayGuard")||label.StartsWith("RayGuard-Assoc"))return "\uE770";
        if(label.StartsWith("RayPort")||label.StartsWith("MaDesK"))return "\uE8A9";
        if(label.StartsWith("OneRay")||label.StartsWith("RayOne")||label.StartsWith("Ma Software")||label.StartsWith("MaFamily"))return "\uECA5";
        switch(label)
        {
            case "总览":case "首页":return "\uE80F";
            case "软件家族":return "\uECA5";
            case "设备概览":return "\uE770";
            case "接口设备":return "\uE88E";
            case "详细信息":return "\uE8A5";
            case "空间整理":return "\uE74D";
            case "打开方式":return "\uE8E5";
            case "历史记录":case "插入历史":case "开发历史":return "\uE81C";
            case "白名单":return "\uE73E";
            case "健康体检":return "\uE9D9";
            case "速度测试":return "\uEC4A";
            case "安全弹出":return "\uF847";
            case "全盘扫描":return "\uE721";
            case "文件同步":return "\uE895";
            case "路径追踪":case "文件追踪":return "\uE721";
            case "同步日志":return "\uE8A1";
            case "运行状态":case "项目概览":return "\uE9D9";
            case "调试运行":return "\uE768";
            case "构建发布":return "\uE898";
            case "设置":case "项目设置":return "\uE713";
            case "版本":return "\uE8EC";
            case "家族树":return "\uE8FD";
            case "家族 UI":return "\uE790";
            case "关于":return "\uE946";
            case "图标":return "\uE91B";
            case "AI 诊断":return "\uE950";
            case "刷新磁盘":return "\uE72C";
            case "升级日志":return "\uE777";
            case "工作区管理":case "插件管理":return "\uE74C";
            case "开发":return "\uE943";
            case "日志中心":case "日志管家":case "运行日志":return "\uE8A1";
            default:return "\uE8A5";
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if(!ThemeManager.DrawRailItem(this,e.Graphics))base.OnPaint(e);
    }
}


public static class FamilySidebar
{
    // One draggable slot, with independent tab IDs for all nested pages.
    public sealed class Section : FlowLayoutPanel
    {
        internal readonly Dictionary<int, Button> Items = new Dictionary<int, Button>();
        internal Button Header;
        internal int AnchorIndex = -1;
        internal bool Expanded = true;
        private readonly TabControl tabs;
        private readonly string caption;

        public Section(TabControl tabs, string caption)
        {
            this.tabs = tabs;
            this.caption = caption;
            FlowDirection = FlowDirection.TopDown;
            WrapContents = false;
            Margin = Padding.Empty;
            Height = 0;
            BackColor = Color.Transparent;
        }

        public void AddPage(TabPage page, Button button)
        {
            int id = tabs.TabPages.IndexOf(page);
            if (id < 0) throw new ArgumentException("Missing sidebar page.");
            if (AnchorIndex < 0) AnchorIndex = id;
            Items.Add(id, button);
            button.AccessibleDescription = id.ToString();
            button.Click += delegate { tabs.SelectedTab = page; };
            Controls.Add(button);
            Height += button.Height + button.Margin.Vertical;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            foreach (Control child in Controls) child.Width = Math.Max(1, ClientSize.Width - child.Margin.Horizontal);
        }

        internal void SetExpanded(bool expanded)
        {
            Expanded = expanded;
            var item=Header as FamilyNavButton;
            if(item!=null) { item.Branch=true; item.Expanded=expanded; item.Invalidate(); }
            Visible = expanded;
            Header.Text = (expanded ? "  ▾  " : "  ▸  ") + caption;
            Header.AccessibleName = caption + (expanded ? "，已展开" : "，已折叠");
        }

        internal List<int> Place(FlowLayoutPanel nav, List<int> order, Button[] buttons)
        {
            nav.SuspendLayout();
            int slot = 0;
            List<int> saved = new List<int>();
            foreach (int id in order)
            {
                nav.Controls.SetChildIndex(buttons[id], slot++);
                if (id != AnchorIndex) saved.Add(id);
                else
                {
                    nav.Controls.SetChildIndex(this, slot++);
                    foreach (Button child in Controls) saved.Add(int.Parse(child.AccessibleDescription));
                }
            }
            nav.ResumeLayout(true);
            return saved;
        }
    }

    public static void Attach(Form form, string tech, string zh, string version, Action changelog = null,
        TabPage parentPage = null, TabPage childPage = null, Section section = null)
    {
        if (form == null || (form.Tag as string) == "family-sidebar") return;
        TabControl tc = FindTab(form);
        if (tc == null || tc.TabCount == 0) return;

        string[] names = new string[tc.TabCount];
        for (int i = 0; i < tc.TabCount; i++) names[i] = tc.TabPages[i].Text;

        int parentIndex = parentPage == null ? -1 : tc.TabPages.IndexOf(parentPage);
        int childIndex = childPage == null ? -1 : tc.TabPages.IndexOf(childPage);
        Panel side = Build(form, tech, zh, version, names, delegate(int i)
        {
            try { tc.SelectedIndex = i; } catch { }
        }, changelog, parentIndex, childIndex, section);

        Host(form, side);
        form.Tag = "family-sidebar";
        try { form.MinimumSize = new Size(form.MinimumSize.Width + 240, form.MinimumSize.Height); form.Width = Math.Min(Screen.PrimaryScreen.WorkingArea.Width, Math.Max(form.Width + 240, 1180)); } catch { }

        FamilyTabControl familyTabs = tc as FamilyTabControl;
        if (familyTabs != null) familyTabs.UseSidebar();

        EventHandler sync = delegate
        {
            // Handle recreation can briefly report -1 before the tab is restored.
            if (tc.SelectedIndex < 0) return;
            if (section != null && section.Items.ContainsKey(tc.SelectedIndex) && !section.Expanded)
                section.SetExpanded(true);
            SelectNav(side, tc.SelectedIndex);
        };
        tc.SelectedIndexChanged += sync;
        // 句柄创建前设置 SelectedIndex 不会触发 SelectedIndexChanged（如命令行直接打开某页），
        // 窗口显示时再同步一次，避免侧栏高亮停在第一项。
        form.Shown += sync;
        tc.HandleCreated += delegate
        {
            tc.BeginInvoke((MethodInvoker)delegate
            {
                if (!tc.IsDisposed && tc.IsHandleCreated && !side.IsDisposed)
                    sync(tc, EventArgs.Empty);
            });
        };
        sync(null, EventArgs.Empty);
    }

    public static void AttachActions(Form form, string tech, string zh, string version, string[] names, Action<int> onClick, Action changelog = null)
    {
        if (form == null || (form.Tag as string) == "family-sidebar") return;
        Panel side = Build(form, tech, zh, version, names, onClick, changelog,commands:true);
        Host(form, side);
        form.Tag = "family-sidebar";
        try { form.MinimumSize = new Size(form.MinimumSize.Width + 240, form.MinimumSize.Height); form.Width = Math.Min(Screen.PrimaryScreen.WorkingArea.Width, Math.Max(form.Width + 240, 1180)); } catch { }
    }

    // 侧栏互斥高亮：先把所有项恢复常态（背景与前景都要还原），再高亮当前项
    private static void SelectNav(Panel side, int index)
    {
        FlowLayoutPanel nav = null;
        foreach (Control c in side.Controls)
        {
            if (c.Name == "familySidebarNav") { nav = c as FlowLayoutPanel; break; }
        }
        if (nav == null || nav.Controls.Count == 0 || (nav is SidebarList && ((SidebarList)nav).Commands)) return;
        Button selectedButton = null;
        Section section = null;
        foreach (Control child in nav.Controls)
            if (child is Section) section = (Section)child;
        if (section != null && section.Items.TryGetValue(index, out selectedButton) && !section.Expanded)
            selectedButton = section.Header;
        foreach (Control control in nav.Controls)
        {
            Button button = control as Button;
            int pageIndex;
            if (selectedButton == null && button != null && int.TryParse(button.AccessibleDescription, out pageIndex) && pageIndex == index)
            {
                selectedButton = button;
                break;
            }
        }
        if (selectedButton == null && nav.Controls.Count > 0) selectedButton = nav.Controls[0] as Button;
        foreach (Control control in nav.Controls)
        {
            Button button = control as Button;
            if (button == null) continue;
            string role = button == selectedButton ? "theme-selected" : "theme-nav";
            if ((button.Tag as string) != role)
            {
                button.Tag = role;
                ThemeManager.StyleButton(button);
            }
        }
        if (section != null)
            foreach (Button child in section.Items.Values)
            {
                string role = child == selectedButton ? "theme-selected" : "theme-nav";
                if (child.Tag as string == role) continue;
                child.Tag = role;
                ThemeManager.StyleButton(child);
            }
        bool changed=(nav.Tag as string)!=index.ToString();
        nav.Tag = index.ToString();
        if (changed && selectedButton!=null && selectedButton.Visible && nav.IsHandleCreated)
            nav.ScrollControlIntoView(selectedButton);
    }

    // 主题刷新会重设所有按钮配色，这里按记录的索引恢复侧栏选中态
    public static void Refresh(Form form)
    {
        if (form == null) return;
        foreach (Control c in form.Controls)
        {
            Panel side = c as Panel;
            if (side == null) continue;
            RefreshIn(side);
        }
    }

    private static void RefreshIn(Panel side)
    {
        foreach (Control c in side.Controls)
        {
            if (c.Name == "familySidebarNav")
            {
                FlowLayoutPanel nav = c as FlowLayoutPanel;
                if (nav == null) return;
                int idx = 0;
                try { idx = int.Parse((nav.Tag as string) ?? "0"); } catch { }
                if (idx < 0) idx = 0;
                SelectNav(side, idx);
                return;
            }
            Panel sub = c as Panel;
            if (sub != null) RefreshIn(sub);
        }
    }

    private static void Host(Form form, Panel side)
    {
        Control[] olds = new Control[form.Controls.Count];
        form.Controls.CopyTo(olds, 0);
        TableLayoutPanel shell = new TableLayoutPanel();
        shell.Dock = DockStyle.Fill;
        shell.ColumnCount = 2;
        shell.RowCount = 1;
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240F));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        shell.BackColor = ThemeManager.FormBack;
        form.Controls.Clear();
        Panel content = new Panel();
        content.Dock = DockStyle.Fill;
        content.BackColor = ThemeManager.FormBack;
        foreach (Control c in olds) content.Controls.Add(c);
        side.Dock = DockStyle.Fill;
        shell.Margin=side.Margin=content.Margin=Padding.Empty;
        shell.Controls.Add(side, 0, 0);
        shell.Controls.Add(content, 1, 0);
        form.Controls.Add(shell);
        // Reserve more room for content on smaller desktops without hiding navigation labels.
        EventHandler fitRail = delegate
        {
            int width = shell.ClientSize.Width;
            if (width < 480 || shell.IsDisposed) return;
            int rail = width < 1120 ? 196 : width < 1250 ? 216 : 240;
            if (shell.ColumnStyles[0].Width != rail) shell.ColumnStyles[0].Width = rail;
        };
        shell.ClientSizeChanged += fitRail;
        form.Shown += fitRail;
        fitRail(null, EventArgs.Empty);
    }
    private static TabControl FindTab(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            TabControl tc = c as TabControl;
            if (tc != null) return tc;
            TabControl sub = FindTab(c);
            if (sub != null) return sub;
        }
        return null;
    }

    private static string OrderFile
    {
        get { return System.IO.Path.Combine(Standalone.Home, "sidebar-order.ini"); }
    }

    private static List<int> LoadOrder(string tech, string[] names)
    {
        List<int> order = new List<int>();
        string prefix = "order." + tech + "=";
        try
        {
            foreach (string line in System.IO.File.ReadAllLines(OrderFile, Encoding.UTF8))
            {
                if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (string savedName in line.Substring(prefix.Length).Split('|'))
                {
                    int index = Array.IndexOf(names, RayDisplay.SidebarLabel(savedName));
                    if (index >= 0 && !order.Contains(index)) order.Add(index);
                }
                break;
            }
        }
        catch { }
        for (int i = 0; i < names.Length; i++) if (!order.Contains(i)) order.Add(i);
        return order;
    }

    private static void SaveOrder(string tech, string[] names, List<int> order)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(OrderFile));
            List<string> lines = new List<string>();
            if (System.IO.File.Exists(OrderFile))
                foreach (string line in System.IO.File.ReadAllLines(OrderFile, Encoding.UTF8))
                    if (!line.StartsWith("order." + tech + "=", StringComparison.OrdinalIgnoreCase)) lines.Add(line);
            List<string> savedNames = new List<string>();
            foreach (int index in order) if (index >= 0 && index < names.Length) savedNames.Add(names[index]);
            lines.Add("order." + tech + "=" + string.Join("|", savedNames.ToArray()));
            System.IO.File.WriteAllLines(OrderFile, lines.ToArray(), new UTF8Encoding(true));
        }
        catch { }
    }

    private static void KeepChildAfterParent(List<int> order, int parent, int child)
    {
        if (parent < 0 || child < 0 || parent == child || !order.Contains(parent) || !order.Remove(child)) return;
        order.Insert(order.IndexOf(parent) + 1, child);
    }

    private sealed class SidebarList : FlowLayoutPanel
    {
        internal bool Commands;
        internal SidebarList()
        {
            DoubleBuffered=true;
            AccessibleName="功能导航";
            AccessibleRole=AccessibleRole.List;
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if(key!=Keys.Up && key!=Keys.Down && key!=Keys.Home && key!=Keys.End)
                return base.ProcessCmdKey(ref msg,key);
            var rows=new List<Button>();
            foreach(Control item in Controls)
            {
                if(item is Button && item.CanSelect)rows.Add((Button)item);
                if(item is Section && item.Visible)
                    foreach(Control child in item.Controls)
                        if(child is Button && child.CanSelect)rows.Add((Button)child);
            }
            int i=rows.FindIndex(delegate(Button b){return b.Focused;});
            if(i<0)return base.ProcessCmdKey(ref msg,key);
            int target=key==Keys.Home ? 0 : key==Keys.End ? rows.Count-1 :
                Math.Max(0,Math.Min(rows.Count-1,i+(key==Keys.Down?1:-1)));
            rows[target].Focus();
            ScrollControlIntoView(rows[target]);
            return true;
        }
    }

    private static Panel Build(Form form, string tech, string zh, string version, string[] names, Action<int> onClick, Action changelog,
        int parentIndex = -1, int childIndex = -1, Section section = null, bool commands = false)
    {
        Panel side = new Panel();
        side.Dock = DockStyle.Left;
        side.Width = 240;
        side.Tag = "theme-rail";
        side.BackColor = ThemeManager.MenuBack;

        PictureBox logo = new PictureBox();
        logo.Location = new Point(18, 19);
        logo.Size = ThemeManager.Refined ? new Size(42, 42) : new Size(46, 46);
        logo.SizeMode = PictureBoxSizeMode.Zoom;
        try
        {
            if (form.Icon != null) using (Icon ic = new Icon(form.Icon, 64, 64)) logo.Image = ic.ToBitmap();
            else using (Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath)) logo.Image = ic.ToBitmap();
        }
        catch { }
        logo.AccessibleName=RayDisplay.Name(tech)+" "+zh;
        logo.AccessibleRole=AccessibleRole.Graphic;
        side.Controls.Add(logo);

        Label app = new Label();
        app.Text = RayDisplay.Name(tech);
        app.AccessibleName=app.Text;
        app.Font = new Font(ThemeManager.Refined ? "Segoe UI Semibold" : "Segoe UI", 10.5F, ThemeManager.Refined ? FontStyle.Regular : FontStyle.Bold);
        app.AutoSize = false;
        app.AutoEllipsis = true;
        app.Size = new Size(154, Math.Max(23,app.Font.Height+1));
        app.Location = new Point(75, 14);
        side.Controls.Add(app);

        Label zhLabel = new Label();
        zhLabel.Text = zh;
        zhLabel.Tag="theme-muted";
        zhLabel.Font = new Font("Microsoft YaHei UI", 8.5F);
        zhLabel.ForeColor = ThemeManager.SubText;
        zhLabel.AutoSize = false;
        zhLabel.AutoEllipsis = true;
        zhLabel.Size = new Size(154, Math.Max(20,zhLabel.Font.Height+1));
        zhLabel.Location = new Point(74, app.Bottom+1);
        side.Controls.Add(zhLabel);

        Label ver = new Label();
        ver.Text = "v" + version;
        ver.Tag="theme-muted";
        ver.Font = new Font("Microsoft YaHei UI", 8F);
        ver.ForeColor = ThemeManager.SubText;
        ver.AutoSize = true;
        ver.Location = new Point(75, zhLabel.Bottom+1);
        side.Controls.Add(ver);

        Panel line = new Panel();
        line.BackColor = ThemeManager.Border;
        line.Tag = "theme-keep";
        side.BackColorChanged += delegate { line.BackColor=ThemeManager.Border; };
        line.Location = new Point(18, Math.Max(92,ver.Bottom+9));
        line.Size = new Size(198, 1);
        side.Controls.Add(line);

        FlowLayoutPanel nav = new SidebarList();
        nav.Name = "familySidebarNav";
        ((SidebarList)nav).Commands=commands;
        nav.Location = new Point(10, line.Bottom+10);
        nav.Size = new Size(212, 1);
        nav.AutoScroll = true;
        nav.FlowDirection = FlowDirection.TopDown;
        nav.WrapContents = false;
        nav.BackColor = Color.Transparent;
        side.Controls.Add(nav);

        List<int> pageOrder = LoadOrder(tech, names);
        KeepChildAfterParent(pageOrder, parentIndex, childIndex);
        if (section != null)
            pageOrder.RemoveAll(delegate(int id) { return id != section.AnchorIndex && section.Items.ContainsKey(id); });
        Button[] navButtons = new Button[names.Length];
        FlowDragReorder dragReorder = FlowDragReorder.Attach(
            side,
            nav,
            pageOrder,
            delegate(Button btn)
            {
                int id = 0;
                int.TryParse(btn.AccessibleDescription, out id);
                return id;
            },
            delegate(Button btn)
            {
                if(commands)return false;
                int selectedIndex;
                int btnIndex;
                if (section != null && btn == section.Header)
                    return !section.Expanded && int.TryParse(nav.Tag as string, out selectedIndex) && section.Items.ContainsKey(selectedIndex);
                return int.TryParse(nav.Tag as string, out selectedIndex)
                    && int.TryParse(btn.AccessibleDescription, out btnIndex)
                    && selectedIndex == btnIndex;
            },
            delegate(List<int> updatedOrder, Button movedBtn)
            {
                if (parentIndex >= 0 && childIndex >= 0)
                {
                    KeepChildAfterParent(updatedOrder, parentIndex, childIndex);
                    for (int i = 0; i < updatedOrder.Count; i++)
                        nav.Controls.SetChildIndex(navButtons[updatedOrder[i]], i);
                }
                SaveOrder(tech, names, section == null ? updatedOrder : section.Place(nav, updatedOrder, navButtons));
                int selectedIndex;
                if (!int.TryParse(nav.Tag as string, out selectedIndex)) selectedIndex = 0;
                SelectNav(side, selectedIndex);
            });
        for (int position = 0; position < pageOrder.Count; position++)
        {
            int pageIndex = pageOrder[position];
            Button b = new FamilyNavButton(names[pageIndex]);
            b.Tag="theme-nav";
            navButtons[pageIndex] = b;
            b.Text = "  " + names[pageIndex];
            b.AccessibleName = names[pageIndex];
            if (parentIndex >= 0 && pageIndex == childIndex && childIndex != parentIndex)
            {
                b.Text = names[pageIndex];
                b.Padding = new Padding(24, 0, 0, 0);
                b.AccessibleName = names[parentIndex] + " / " + names[pageIndex];
            }
            b.AccessibleDescription = pageIndex.ToString();
            b.Size = new Size(214, 42);
            b.Margin = new Padding(0, 0, 0, 5);
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.Font = new Font("Microsoft YaHei UI", 9.5F);
            b.AutoEllipsis = true;
            b.Cursor = Cursors.Hand;
            if (section != null && pageIndex == section.AnchorIndex)
            {
                section.Header = b;
                b.Name = "productGroup";
                section.SetExpanded(true);
                b.Click += delegate
                {
                    if (dragReorder.ConsumeJustDragged(b)) return;
                    section.SetExpanded(!section.Expanded);
                    int selected;
                    if (int.TryParse(nav.Tag as string, out selected)) SelectNav(side, selected);
                };
            }
            else b.Click += delegate
            {
                if (dragReorder.ConsumeJustDragged(b)) return;
                try { onClick(pageIndex); } catch { }
                SelectNav(side, pageIndex);
            };
            dragReorder.Bind(b);
            ThemeManager.StyleButton(b);
            nav.Controls.Add(b);
            if (section != null && b == section.Header) nav.Controls.Add(section);
        }
        if (!commands && nav.Controls.Count > 0) SelectNav(side, pageOrder[0]);



        // 升级日志固定入口
        Button logBtn = new FamilyNavButton("升级日志") { Tag="theme-nav" };
        logBtn.Text = "  升级日志";
        logBtn.Size = new Size(214, 36);
        logBtn.TextAlign = ContentAlignment.MiddleLeft;
        logBtn.FlatStyle = FlatStyle.Flat;
        logBtn.FlatAppearance.BorderSize = 0;
        logBtn.Font = new Font("Microsoft YaHei UI", 9F);
        logBtn.Cursor = Cursors.Hand;
        if (changelog != null) logBtn.Click += delegate { try { changelog(); } catch { } };
        side.Controls.Add(logBtn);
        // 顶部菜单保留，保证升级日志/设置/帮助始终可达

        // 底部固定按钮区：升级日志 / 更多
        Panel bottomBar = new Panel();
        bottomBar.Dock = DockStyle.Bottom;
        bottomBar.Height = 88;
        bottomBar.BackColor = ThemeManager.Surface;
        System.Collections.Generic.List<Control> bottomButtons = new System.Collections.Generic.List<Control>();
        foreach (Control bc in side.Controls)
        {
            Button bb = bc as Button;
            if (bb != null && (bb.Text.IndexOf("升级日志") >= 0 || bb.Text.IndexOf("更多") >= 0)) bottomButtons.Add(bb);
        }
        foreach (Control bc in bottomButtons)
        {
            side.Controls.Remove(bc);
            bc.Dock = DockStyle.Top;
            bc.Height = 36;
            bc.Width = 214;
            bottomBar.Controls.Add(bc);
        }
        bottomBar.Padding = new Padding(12, 8, 12, 8);
        bottomBar.Height = 52;
        bottomBar.Tag = "theme-rail";
        side.Controls.Add(bottomBar);
        ToolTip hints = new ToolTip { ShowAlways = true, InitialDelay = 450, AutoPopDelay = 15000 };
        side.Disposed += delegate { hints.Dispose(); };
        foreach (Control item in nav.Controls) {
            if (item is Button) hints.SetToolTip(item,item.AccessibleName);
            if (item is Section) foreach (Control child in item.Controls)
                hints.SetToolTip(child, child.AccessibleName ?? child.Text.Trim());
        }
        bool layingOut=false;
        EventHandler layoutNav = delegate
        {
            if(layingOut || side.IsDisposed || nav.IsDisposed)return;
            layingOut=true;
            try {
            int w = side.ClientSize.Width;
            bool compact = w < 224;
            int inset = compact ? 12 : 18;
            int iconSize = compact ? 36 : 46;
            int left = inset + iconSize + (compact ? 8 : 11);
            int room = Math.Max(1,w-left-6);
            int top = compact ? 10 : 14;
            logo.SetBounds(inset,top+3,iconSize,iconSize);
            app.SetBounds(left,top,room,app.Font.Height+2);
            zhLabel.SetBounds(left,app.Bottom+1,room,zhLabel.Font.Height+2);
            ver.Location = new Point(ver.PreferredWidth > room ? inset : left, zhLabel.Bottom+1);
            line.SetBounds(inset,ver.Bottom+10,Math.Max(1,w-2*inset),1);
            bottomBar.Height = Math.Max(52,logBtn.Font.Height+30);
            logBtn.Height = bottomBar.Height - bottomBar.Padding.Vertical;
            nav.Location = new Point(compact ? 6 : 10,line.Bottom+9);
            nav.Size = new Size(Math.Max(1,w - nav.Left*2),
                Math.Max(1, side.ClientSize.Height - bottomBar.Height - nav.Top - 8));
            int count=0, fixedHeight=0;
            foreach(Control item in nav.Controls) {
                var children=item as Section;
                if(children==null)count++;
                else if(children.Expanded)fixedHeight+=children.Height+children.Margin.Vertical;
            }
            int row=Math.Max(38,Math.Min(50,(nav.Height-fixedHeight)/Math.Max(1,count)));
            int spacing=row>=44 ? 4 : 2;
            int height=0;
            foreach(Control item in nav.Controls)
            {
                Section group=item as Section;
                if(group==null) {
                    item.Height=Math.Max(item.Font.Height+10,row-spacing);
                    item.Margin=new Padding(0,0,0,spacing);
                }
                if(group==null || group.Expanded) height+=item.Height+item.Margin.Vertical;
            }
            int available=nav.Width-(height>nav.Height ? SystemInformation.VerticalScrollBarWidth : 0);
            bool omitIcons=false;
            int labelRoom=available-26-Math.Max(24,FamilyNavButton.IconFont.Height+2);
            foreach(Control item in nav.Controls)
            {
                FamilyNavButton b=item as FamilyNavButton;
                if(b!=null && TextRenderer.MeasureText(b.Caption,b.Font,Size.Empty,
                    TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width>labelRoom)
                    omitIcons=true;
            }
            nav.SuspendLayout();
            try {
                foreach(Control item in nav.Controls)
                {
                    FamilyNavButton b=item as FamilyNavButton;
                    if(b!=null && b.HideGlyph!=omitIcons) { b.HideGlyph=omitIcons; b.Invalidate(); }
                    item.Width=Math.Max(1,available-item.Margin.Horizontal-2);
                }
            }
            finally { nav.ResumeLayout(true); }
            } finally { layingOut=false; }
        };
        if(section!=null) section.VisibleChanged+=layoutNav;
        nav.FontChanged += layoutNav;
        side.Resize += layoutNav;
        form.Shown += layoutNav;
        layoutNav(side, EventArgs.Empty);
        Panel sidebarEdge = new Panel();
        sidebarEdge.Dock = DockStyle.Right;
        sidebarEdge.Width = 1;
        sidebarEdge.BackColor = ThemeManager.Border;
        side.Controls.Add(sidebarEdge);

        return side;
    }
}
