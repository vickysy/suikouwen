// 随口问（Windows 版）：一个悬浮的、问完就丢的问答小窗。
// WinForms + .NET Framework 4.8，Win10 / Win11 自带运行环境，不用另外安装。
// 每次提问只发给 DeepSeek，不存任何对话；小窗开着时可以追问，关掉就清空。

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SuiKouWen
{
    // ---------- 可以改的设置 ----------

    static class Config
    {
        public const string Version = "1.0.0";
        public const string Model = "deepseek-flash";
        public const string KeyPage = "https://platform.deepseek.com/api_keys";
        public const int MaxTurns = 6;
        public const int MaxSources = 5;

        // 全局快捷键：Alt + Q（Windows 上微信截图默认占了 Alt + A）
        public const uint HotKeyModifiers = 0x0001 | 0x4000; // MOD_ALT | MOD_NOREPEAT
        public const uint HotKeyVk = 0x51;                   // Q

        public static string ApiUrl
        {
            get
            {
#if DEBUG
                // 只在测试版里：可以把接口换成本机的假服务器，正式版没有这段。
                string overrideUrl = Environment.GetEnvironmentVariable("SKW_API_URL");
                if (!string.IsNullOrEmpty(overrideUrl)) return overrideUrl;
#endif
                return "https://api.deepseek.com/chat/completions";
            }
        }

        public const string SystemPrompt =
            "你是一个随口问答助手。直接给出答案，不寒暄，不反问，尽量在三五句话内说完；" +
            "问题需要时可以多写几句。用户用什么语言问，就用什么语言答；" +
            "问某个词用英文怎么说，先给最常用的说法，再补一句用法区别。" +
            "只用纯文本，不要用 Markdown 符号（不要星号、井号、反引号）。" +
            "你可以联网搜索。翻译、常识这类问题直接回答，不用搜；" +
            "需要最新信息、价格、具体链接，或者你拿不准的事实，就先搜再答。" +
            "只给搜索结果里真实存在的链接，不要编链接；搜不到就直说没搜到。" +
            "用户追问时结合前面的对话回答。";

        public const string Welcome =
            "这是随口问：问一句，答完就走，关掉小窗就清空，不留记录。\n\n" +
            "· 点屏幕上的「问」圆球，或按 Alt + Q 呼出；圆球可以拖到任何地方\n" +
            "· 第一次提问时会请你填一个 DeepSeek API Key（自己在 platform.deepseek.com 申请，按用量付费）\n" +
            "· 右键点圆球：设置 Key、开机自动启动、退出";

        public const string FirstPlaceholder = "随口问一句，回车发送";
        public const string FollowPlaceholder = "接着问，或按 Esc 清空";
    }

    // ---------- 系统接口 ----------

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X; public int Y; public POINT(int x, int y) { X = x; Y = y; } }

    [StructLayout(LayoutKind.Sequential)]
    struct SIZE { public int CX; public int CY; public SIZE(int cx, int cy) { CX = cx; CY = cy; } }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CHARFORMAT2
    {
        public int cbSize;
        public uint dwMask;
        public uint dwEffects;
        public int yHeight;
        public int yOffset;
        public int crTextColor;
        public byte bCharSet;
        public byte bPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szFaceName;
        public short wWeight;
        public short sSpacing;
        public int crBackColor;
        public int lcid;
        public int dwReserved;
        public short sStyle;
        public short wKerning;
        public byte bUnderlineType;
        public byte bAnimation;
        public byte bRevAuthor;
        public byte bReserved1;
    }

    static class Native
    {
        public const int WM_HOTKEY = 0x0312;
        public const int EM_SETCUEBANNER = 0x1501;
        public const int EM_GETSCROLLPOS = 0x04DD;
        public const int EM_SETSCROLLPOS = 0x04DE;
        public const int EM_SETCHARFORMAT = 0x0444;
        public const int SCF_SELECTION = 1;
        public const uint CFM_LINK = 0x20;
        public const uint CFE_LINK = 0x20;

        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref POINT lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref CHARFORMAT2 lParam);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    }

    // ---------- 本机保存的小设置（注册表：当前用户） ----------

    static class Settings
    {
        const string Path = @"Software\SuiKouWen";
        const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "SuiKouWen";

        public static int GetInt(string name, int fallback)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Path))
                {
                    object v = k == null ? null : k.GetValue(name);
                    return v is int ? (int)v : fallback;
                }
            }
            catch { return fallback; }
        }

        public static void SetInt(string name, int value)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Path)) k.SetValue(name, value, RegistryValueKind.DWord);
            }
            catch { }
        }

        public static bool AutoStart
        {
            get
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunPath)) return k != null && k.GetValue(RunName) != null;
                }
                catch { return false; }
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunPath))
                {
                    if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(RunName, false);
                }
            }
        }
    }

    // ---------- API Key：用 Windows 自带的加密存在本机，只有当前用户能解开 ----------

    static class KeyStore
    {
        static string Dir { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SuiKouWen"); } }
        static string FilePath { get { return System.IO.Path.Combine(Dir, "deepseek-key"); } }

        public static string Load()
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("SKW_NOKEY") != null) return null;
            string testKey = Environment.GetEnvironmentVariable("SKW_KEY");
            if (!string.IsNullOrEmpty(testKey)) return testKey;
#endif
            try
            {
                if (!File.Exists(FilePath)) return null;
                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
                string key = Encoding.UTF8.GetString(plain).Trim();
                return key.Length == 0 ? null : key;
            }
            catch { return null; }
        }

        public static void Save(string key)
        {
            Directory.CreateDirectory(Dir);
            byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(FilePath, data);
        }
    }

    // ---------- 颜色：跟着系统的浅色 / 深色 ----------

    static class Theme
    {
        public static readonly bool Dark = ReadDark();
        public static Color Bg { get { return Dark ? Color.FromArgb(40, 40, 42) : Color.FromArgb(246, 246, 247); } }
        public static Color Fg { get { return Dark ? Color.FromArgb(236, 236, 236) : Color.FromArgb(28, 28, 30); } }
        public static Color Secondary { get { return Dark ? Color.FromArgb(165, 165, 170) : Color.FromArgb(110, 110, 115); } }
        public static Color Tertiary { get { return Dark ? Color.FromArgb(120, 120, 125) : Color.FromArgb(160, 160, 165); } }
        public static Color Line { get { return Dark ? Color.FromArgb(70, 70, 74) : Color.FromArgb(218, 218, 222); } }
        public static Color Link { get { return Dark ? Color.FromArgb(110, 170, 255) : Color.FromArgb(0, 102, 204); } }

        static bool ReadDark()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        public static float Scale
        {
            get
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
            }
        }

        public static bool IsWin11 { get { return Environment.OSVersion.Version.Build >= 22000; } }
        public const string UiFont = "Microsoft YaHei UI";

        public static FontFamily Family()
        {
            try { return new FontFamily(UiFont); }
            catch { return new FontFamily(SystemFonts.MessageBoxFont.FontFamily.Name); }
        }
    }

    // ---------- JSON 小工具 ----------

    static class Json
    {
        static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static string Write(object o) { return Serializer.Serialize(o); }
        public static Dictionary<string, object> Read(string s)
        {
            try { return Serializer.Deserialize<Dictionary<string, object>>(s); } catch { return null; }
        }
        public static object Get(object o, string key)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }
        public static string Str(object o, string key) { return Get(o, key) as string; }
        public static IList List(object o) { return o as IList; }
    }

    // ---------- 悬浮球 ----------

    class BubbleForm : Form
    {
        public Action Clicked;
        public Action Moved;
        public Action HotKey;
        public Func<ContextMenuStrip> MenuProvider;

        readonly int size;      // 看得见的圆的直径
        readonly int margin;    // 窗口比圆大一圈，给阴影留位置
        Point downMouse, downLocation;
        bool down, dragged;

        public BubbleForm()
        {
            float s = Theme.Scale;
            size = (int)(48 * s);
            margin = (int)(8 * s);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(size + margin * 2, size + margin * 2);

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int x = Settings.GetInt("BubbleX", wa.Right - size - (int)(40 * s));
            int y = Settings.GetInt("BubbleY", wa.Top + (int)(120 * s));
            Location = new Point(x - margin, y - margin);
            KeepOnScreen();
        }

        /// 看得见的那个圆在屏幕上的位置。
        public Rectangle Circle { get { return new Rectangle(Left + margin, Top + margin, size, size); } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000; // LAYERED | TOOLWINDOW | NOACTIVATE
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Render();
            if (!Native.RegisterHotKey(Handle, 1, Config.HotKeyModifiers, Config.HotKeyVk))
            {
                Program.Log("快捷键 Alt+Q 没注册上（可能被别的软件占用）");
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            Native.UnregisterHotKey(Handle, 1);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && HotKey != null) HotKey();
            base.WndProc(ref m);
        }

        void KeepOnScreen()
        {
            Rectangle c = Circle;
            foreach (Screen sc in Screen.AllScreens) if (sc.WorkingArea.IntersectsWith(c)) return;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - size - (int)(40 * Theme.Scale) - margin, wa.Top + (int)(120 * Theme.Scale) - margin);
        }

        /// 用带透明度的位图画圆球（边缘平滑），交给系统合成。
        void Render()
        {
            using (Bitmap bmp = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    RectangleF circle = new RectangleF(margin, margin, size, size);
                    // 很淡的一圈阴影
                    for (int i = margin; i >= 1; i--)
                    {
                        int alpha = (int)(26f * (margin - i + 1) / margin);
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha / 2, 0, 0, 0)))
                        {
                            g.FillEllipse(b, circle.X - i, circle.Y - i + margin / 4f, circle.Width + i * 2, circle.Height + i * 2);
                        }
                    }
                    Color fill = Theme.Dark ? Color.FromArgb(235, 52, 52, 56) : Color.FromArgb(235, 252, 252, 253);
                    using (SolidBrush b = new SolidBrush(fill)) g.FillEllipse(b, circle);
                    using (Pen p = new Pen(Theme.Dark ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0), 1f)) g.DrawEllipse(p, circle);

                    using (GraphicsPath path = new GraphicsPath())
                    using (FontFamily ff = Theme.Family())
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        path.AddString("问", ff, (int)FontStyle.Bold, size * 0.42f, circle, sf);
                        using (SolidBrush b = new SolidBrush(Theme.Fg)) g.FillPath(b, path);
                    }
                }

                IntPtr screenDc = Native.GetDC(IntPtr.Zero);
                IntPtr memDc = Native.CreateCompatibleDC(screenDc);
                IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr old = Native.SelectObject(memDc, hBitmap);
                SIZE sz = new SIZE(bmp.Width, bmp.Height);
                POINT src = new POINT(0, 0);
                POINT dst = new POINT(Left, Top);
                BLENDFUNCTION blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref sz, memDc, ref src, 0, ref blend, 2);
                Native.SelectObject(memDc, old);
                Native.DeleteObject(hBitmap);
                Native.DeleteDC(memDc);
                Native.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                down = true; dragged = false;
                downMouse = Cursor.Position; downLocation = Location;
            }
            else if (e.Button == MouseButtons.Right && MenuProvider != null)
            {
                Native.SetForegroundWindow(Handle);   // 这样点别处菜单才会收起
                MenuProvider().Show(Cursor.Position);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (down)
            {
                Point p = Cursor.Position;
                int dx = p.X - downMouse.X, dy = p.Y - downMouse.Y;
                if (dragged || Math.Abs(dx) + Math.Abs(dy) >= 5)
                {
                    dragged = true;
                    Location = new Point(downLocation.X + dx, downLocation.Y + dy);
                    if (Moved != null) Moved();
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && down)
            {
                down = false;
                if (dragged)
                {
                    Settings.SetInt("BubbleX", Circle.X);
                    Settings.SetInt("BubbleY", Circle.Y);
                }
                else if (Clicked != null) Clicked();
            }
            base.OnMouseUp(e);
        }
    }

    // ---------- 填 Key 的小对话框 ----------

    class KeyDialog : Form
    {
        readonly TextBox field;
        public string Key;

        public KeyDialog()
        {
            float s = Theme.Scale;
            Text = "填入 DeepSeek API Key";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font(Theme.UiFont, 9.5f);
            ClientSize = new Size((int)(420 * s), (int)(170 * s));

            Label label = new Label
            {
                Text = "在 platform.deepseek.com 的「API Keys」里创建一个，粘贴到下面。Key 加密存在这台电脑上，只发给 DeepSeek。还没有 Key 就点「去申请」，申请好再回来填。",
                Location = new Point((int)(16 * s), (int)(14 * s)),
                Size = new Size((int)(388 * s), (int)(62 * s))
            };
            field = new TextBox
            {
                UseSystemPasswordChar = true,
                Location = new Point((int)(16 * s), (int)(82 * s)),
                Width = (int)(388 * s)
            };
            Button apply = new Button { Text = "去申请", Location = new Point((int)(16 * s), (int)(124 * s)), Size = new Size((int)(84 * s), (int)(30 * s)) };
            Button cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point((int)(224 * s), (int)(124 * s)), Size = new Size((int)(84 * s), (int)(30 * s)) };
            Button save = new Button { Text = "保存", Location = new Point((int)(320 * s), (int)(124 * s)), Size = new Size((int)(84 * s), (int)(30 * s)) };
            apply.Click += delegate { Program.OpenUrl(Config.KeyPage); };
            save.Click += delegate
            {
                string k = field.Text.Trim();
                if (k.Length == 0) return;
                Key = k;
                DialogResult = DialogResult.OK;
            };
            AcceptButton = save; CancelButton = cancel;
            Controls.Add(label); Controls.Add(field); Controls.Add(apply); Controls.Add(cancel); Controls.Add(save);
        }
    }

    // ---------- 问答小窗 ----------

    class AskForm : Form
    {
        public Func<Rectangle> BubbleRect;

        readonly float s = Theme.Scale;
        readonly int W, pad, collapsed, footer, maxAnswer, radius;
        readonly TextBox input;
        readonly RichTextBox answerBox;
        readonly Label hint;
        readonly Button copyButton;
        readonly Font answerFont, questionFont, sourceFont, iconFont;

        readonly List<Dictionary<string, object>> history = new List<Dictionary<string, object>>();
        readonly Dictionary<string, string> linkTargets = new Dictionary<string, string>();
        static readonly HttpClient Http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        HttpResponseMessage liveResponse;
        string currentQuestion;
        public string Answer = "";
        int turnId;
        int questionStart, answerStart;
        bool userScrolled, pinning, showingWelcome, hasAnswerArea;
        string pendingQuestion;

        public AskForm()
        {
            W = (int)(480 * s); pad = (int)(20 * s); collapsed = (int)(60 * s);
            footer = (int)(40 * s); maxAnswer = (int)(380 * s); radius = (int)(18 * s);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            ClientSize = new Size(W, collapsed);

            answerFont = new Font(Theme.UiFont, 11f);
            questionFont = new Font(Theme.UiFont, 9.5f, FontStyle.Bold);
            sourceFont = new Font(Theme.UiFont, 9f);
            iconFont = new Font("Segoe MDL2 Assets", 12f);

            input = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Bg,
                ForeColor = Theme.Fg,
                Font = new Font(Theme.UiFont, 13.5f)
            };
            input.HandleCreated += delegate { SetPlaceholder(placeholder); };
            Controls.Add(input);

            answerBox = new RichTextBox
            {
                BorderStyle = BorderStyle.None,
                ReadOnly = true,
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                TabStop = false,
                Font = answerFont,
                Visible = false
            };
            answerBox.BackColor = Theme.Bg;
            answerBox.ForeColor = Theme.Fg;
            answerBox.LinkClicked += OnLinkClicked;
            answerBox.MouseWheel += delegate { userScrolled = true; };
            answerBox.VScroll += delegate { if (!pinning) userScrolled = true; };
            Controls.Add(answerBox);

            hint = new Label
            {
                Text = "Esc 关闭并清空 · 不关可以接着问",
                Font = new Font(Theme.UiFont, 8.5f),
                ForeColor = Theme.Tertiary,
                BackColor = Theme.Bg,
                AutoSize = true,
                Visible = false
            };
            Controls.Add(hint);

            copyButton = new Button
            {
                Text = "复制回答",
                Font = new Font(Theme.UiFont, 8.5f),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Theme.Secondary,
                BackColor = Theme.Bg,
                Size = new Size((int)(76 * s), (int)(24 * s)),
                TabStop = false,
                Visible = false
            };
            copyButton.FlatAppearance.BorderColor = Theme.Line;
            copyButton.Click += delegate { CopyAnswer(); };
            Controls.Add(copyButton);

            Relayout(-1);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080;       // TOOLWINDOW：不出现在 Alt+Tab 里
                cp.ClassStyle |= 0x00020000;    // 系统阴影
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Theme.Dark)
            {
                int on = 1;
                Native.DwmSetWindowAttribute(Handle, 20, ref on, 4);
            }
            ApplyRegion();
        }

        void ApplyRegion()
        {
            if (!IsHandleCreated) return;
            IntPtr rgn = Native.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, radius, radius);
            Region = Region.FromHrgn(rgn);
            Native.DeleteObject(rgn);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Size icon = TextRenderer.MeasureText("", iconFont);
            TextRenderer.DrawText(g, "", iconFont, new Point(pad - (int)(2 * s), (collapsed - icon.Height) / 2), Theme.Secondary);
            if (hasAnswerArea)
            {
                using (Pen p = new Pen(Theme.Line)) g.DrawLine(p, pad, collapsed, W - pad, collapsed);
            }
            // 沿着圆角画一圈细边
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = new GraphicsPath())
            using (Pen p = new Pen(Theme.Line))
            {
                int d = radius, w = Width - 1, h = Height - 1;
                path.AddArc(0, 0, d, d, 180, 90);
                path.AddArc(w - d, 0, d, d, 270, 90);
                path.AddArc(w - d, h - d, d, d, 0, 90);
                path.AddArc(0, h - d, d, d, 90, 90);
                path.CloseFigure();
                g.DrawPath(p, path);
            }
        }

        string placeholder = Config.FirstPlaceholder;

        void SetPlaceholder(string text)
        {
            placeholder = text;
            if (input.IsHandleCreated) Native.SendMessage(input.Handle, Native.EM_SETCUEBANNER, (IntPtr)1, text);
        }

        /// answerHeight 小于 0 时只显示输入框。小窗的上边缘固定，向下变高。
        void Relayout(int answerHeight)
        {
            hasAnswerArea = answerHeight >= 0;
            int gap = (int)(12 * s);
            int h = hasAnswerArea ? collapsed + 1 + gap + answerHeight + footer : collapsed;
            if (ClientSize.Height != h || ClientSize.Width != W)
            {
                ClientSize = new Size(W, h);
                ApplyRegion();
            }
            int inputX = pad + (int)(30 * s);
            input.SetBounds(inputX, (collapsed - input.PreferredHeight) / 2, W - inputX - pad, input.PreferredHeight);
            answerBox.SetBounds(pad, collapsed + 1 + gap, W - pad * 2, Math.Max(0, answerHeight));
            hint.Location = new Point(pad, h - footer + (int)(12 * s));
            copyButton.Location = new Point(W - pad - copyButton.Width, h - footer + (int)(8 * s));
            answerBox.Visible = hasAnswerArea;
            hint.Visible = hasAnswerArea;
            copyButton.Visible = hasAnswerArea && Answer.Length > 0;
            Invalidate();
        }

        Point ScrollPos
        {
            get
            {
                POINT p = new POINT(0, 0);
                Native.SendMessage(answerBox.Handle, Native.EM_GETSCROLLPOS, IntPtr.Zero, ref p);
                return new Point(p.X, p.Y);
            }
        }

        int ContentHeight()
        {
            if (answerBox.TextLength == 0) return 0;
            int y = answerBox.GetPositionFromCharIndex(answerBox.TextLength).Y + ScrollPos.Y;
            return y + (int)(answerFont.GetHeight() * 1.45f);
        }

        /// 按内容调整小窗高度，并把当前这一问顶到可见区域最上面。
        void Fit()
        {
            // 先保证文字区已经显示，量出来的位置才准
            if (!hasAnswerArea) Relayout((int)(24 * s));
            int content = ContentHeight();
            Relayout(Math.Min(Math.Max(content, (int)(24 * s)), maxAnswer));
            if (userScrolled) return;
            int qy = answerBox.GetPositionFromCharIndex(Math.Min(questionStart, Math.Max(0, answerBox.TextLength - 1))).Y + ScrollPos.Y;
            int maxY = Math.Max(0, ContentHeight() - answerBox.ClientSize.Height);
            POINT target = new POINT(0, Math.Min(qy, maxY));
            pinning = true;
            Native.SendMessage(answerBox.Handle, Native.EM_SETSCROLLPOS, IntPtr.Zero, ref target);
            pinning = false;
        }

        void PositionNearBubble()
        {
            Rectangle b = BubbleRect();
            Rectangle wa = Screen.FromRectangle(b).WorkingArea;
            int full = collapsed + 1 + (int)(12 * s) + maxAnswer + footer;
            int gap = (int)(10 * s), edge = (int)(12 * s);
            int x = b.Left, top = b.Bottom + gap;
            if (top + full > wa.Bottom - edge)
            {
                top = b.Top;
                x = (b.Left - gap - W >= wa.Left + edge) ? b.Left - gap - W : b.Right + gap;
            }
            x = Math.Max(Math.Min(x, wa.Right - W - edge), wa.Left + edge);
            top = Math.Max(Math.Min(top, wa.Bottom - edge - full), wa.Top + edge);
            Location = new Point(x, top);
        }

        public void FollowBubble() { if (Visible) PositionNearBubble(); }

        public void Toggle() { if (Visible) HidePanel(); else ShowPanel(); }

        public void HotKeyPressed()
        {
            if (Visible && ContainsFocus) HidePanel(); else ShowPanel();
        }

        public void ShowPanel()
        {
            PositionNearBubble();
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
            input.Focus();
        }

        /// 关掉就把这几轮问答全部清掉。
        public void HidePanel()
        {
            turnId++;
            if (liveResponse != null) { try { liveResponse.Dispose(); } catch { } liveResponse = null; }
            Hide();
            input.Clear();
            Answer = "";
            answerBox.Clear();
            history.Clear();
            linkTargets.Clear();
            currentQuestion = null;
            questionStart = 0; answerStart = 0;
            userScrolled = false; showingWelcome = false;
            SetPlaceholder(Config.FirstPlaceholder);
            Relayout(-1);
        }

        public void ShowWelcome()
        {
            ShowPanel();
            showingWelcome = true;
            SetAnswer(Config.Welcome, Theme.Secondary);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // 输入法选字时的回车不会到这里（那时系统给的是 ProcessKey）。
            if (keyData == Keys.Escape) { HidePanel(); return true; }
            if (keyData == Keys.Enter && input.Focused) { Submit(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        public void Submit()
        {
            string q = input.Text.Trim();
            if (q.Length == 0) return;
            string key = KeyStore.Load();
            if (key == null)
            {
                pendingQuestion = q;
                PromptForKey();
                return;
            }
            Ask(q, key);
        }

        public void SubmitText(string text) { input.Text = text; Submit(); }

        public void PromptForKey()
        {
            using (KeyDialog dlg = new KeyDialog())
            {
                DialogResult r = dlg.ShowDialog();
                string pending = pendingQuestion;
                pendingQuestion = null;
                if (r != DialogResult.OK || dlg.Key == null) return;
                try { KeyStore.Save(dlg.Key); }
                catch (Exception ex) { MessageBox.Show("Key 没存上：" + ex.Message, "随口问"); return; }
                if (pending != null) { ShowPanel(); Ask(pending, dlg.Key); }
            }
        }

        // ----- 文字区 -----

        void Append(string text, Font font, Color color)
        {
            int start = answerBox.TextLength;
            answerBox.AppendText(text);
            answerBox.Select(start, answerBox.TextLength - start);
            answerBox.SelectionFont = font;
            answerBox.SelectionColor = color;
            answerBox.Select(answerBox.TextLength, 0);
        }

        /// 只改当前这一问的回答部分，前面几轮不动。
        void SetAnswer(string text, Color color)
        {
            int start = Math.Min(answerStart, answerBox.TextLength);
            if (answerBox.TextLength > start)
            {
                answerBox.Select(start, answerBox.TextLength - start);
                answerBox.ReadOnly = false;     // 只读状态下删不掉选中的字
                answerBox.SelectedText = "";
                answerBox.ReadOnly = true;
            }
            Append(text, answerFont, color);
            Fit();
        }

        void MarkLink(int start, int length)
        {
            answerBox.Select(start, length);
            CHARFORMAT2 cf = new CHARFORMAT2();
            cf.cbSize = Marshal.SizeOf(typeof(CHARFORMAT2));
            cf.dwMask = Native.CFM_LINK;
            cf.dwEffects = Native.CFE_LINK;
            Native.SendMessage(answerBox.Handle, Native.EM_SETCHARFORMAT, (IntPtr)Native.SCF_SELECTION, ref cf);
            answerBox.Select(answerBox.TextLength, 0);
        }

        static readonly Regex UrlPattern = new Regex(@"https?://[A-Za-z0-9\-._~:/?#\[\]@!$&'()*+,;=%]+", RegexOptions.Compiled);

        /// 回答正文里的网址做成可以点开的链接。
        void LinkifyAnswer()
        {
            string all = answerBox.Text;
            int start = Math.Min(answerStart, all.Length);
            foreach (Match m in UrlPattern.Matches(all, start))
            {
                string url = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '\'', '"');
                if (url.Length < 10) continue;
                linkTargets[url] = url;
                MarkLink(m.Index, url.Length);
            }
        }

        static bool IsWebUrl(string raw)
        {
            Uri u;
            return Uri.TryCreate(raw, UriKind.Absolute, out u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
        }

        /// 回答引用了哪些网页，列在回答下面，点一下用浏览器打开。
        void AppendSources(IList annotations)
        {
            if (annotations == null) return;
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
            HashSet<string> seen = new HashSet<string>();
            foreach (object a in annotations)
            {
                object c = Json.Get(a, "url_citation");
                string raw = Json.Str(c, "url");
                if (raw == null || !IsWebUrl(raw) || !seen.Add(raw)) continue;   // 只认网页链接
                Uri uri = new Uri(raw);
                string title = (Json.Str(c, "title") ?? "").Trim();
                if (title.Length == 0 || title == raw) title = uri.Host;
                if (title.Length > 40) title = title.Substring(0, 40) + "…";
                string label = title == uri.Host ? title : title + " · " + uri.Host;
                items.Add(new KeyValuePair<string, string>(label, raw));
                if (items.Count == Config.MaxSources) break;
            }
            if (items.Count == 0) return;

            Append("\n\n来源\n", sourceFont, Theme.Tertiary);
            for (int i = 0; i < items.Count; i++)
            {
                string label = (i + 1) + ". " + items[i].Key;
                // 同样的文字指向不同网页时，加看不见的字符区分开
                string existing;
                while (linkTargets.TryGetValue(label, out existing) && existing != items[i].Value) label += "​";
                linkTargets[label] = items[i].Value;
                int start = answerBox.TextLength;
                Append(label, sourceFont, Theme.Tertiary);
                MarkLink(start, label.Length);
                if (i < items.Count - 1) Append("\n", sourceFont, Theme.Tertiary);
            }
            Fit();
        }

        void OnLinkClicked(object sender, LinkClickedEventArgs e)
        {
            string url;
            if (!linkTargets.TryGetValue(e.LinkText, out url)) url = e.LinkText;
            if (IsWebUrl(url)) Program.OpenUrl(url);
        }

        void CopyAnswer()
        {
            if (Answer.Length == 0) return;
            try { Clipboard.SetText(Answer); } catch { return; }
            copyButton.Text = "已复制";
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 1200 };
            t.Tick += delegate { copyButton.Text = "复制回答"; t.Stop(); t.Dispose(); };
            t.Start();
        }

        // ----- 提问 -----

        void Remember(string question, string reply, object toolCalls)
        {
            history.Add(new Dictionary<string, object> { { "role", "user" }, { "content", question } });
            Dictionary<string, object> msg = new Dictionary<string, object> { { "role", "assistant" }, { "content", reply } };
            if (toolCalls != null) msg["server_tool_calls"] = toolCalls;   // 按文档原样带回去
            history.Add(msg);
            while (history.Count > Config.MaxTurns * 2) history.RemoveAt(0);
        }

        /// 告诉模型今天的日期，格式是 DeepSeek 规定的：日期,星期,地点,平台,语言
        static string TodayReminder()
        {
            string[] names = { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };
            DateTime now = DateTime.Now;
            return now.ToString("yyyy-MM-dd") + "," + names[(int)now.DayOfWeek] + ",,App,中文";
        }

        static string ProgressText(object ev)
        {
            if (Json.Str(ev, "type") != "call_started") return null;
            object action = Json.Get(Json.Get(ev, "call"), "action");
            string type = Json.Str(action, "type");
            if (type == "search")
            {
                IList queries = Json.List(Json.Get(action, "queries"));
                List<string> first = new List<string>();
                if (queries != null) foreach (object q in queries) { if (first.Count < 2 && q is string) first.Add((string)q); }
                return first.Count == 0 ? "正在搜索…" : "正在搜索：" + string.Join("、", first) + "…";
            }
            if (type == "read_link" || type == "open_page" || type == "find_in_page")
            {
                string url = Json.Str(action, "url");
                Uri u;
                return url != null && Uri.TryCreate(url, UriKind.Absolute, out u) ? "正在读网页：" + u.Host + "…" : "正在读网页…";
            }
            return null;
        }

        static string FriendlyError(int status, string raw)
        {
            string detail = "";
            string msg = Json.Str(Json.Get(Json.Read(raw), "error"), "message");
            if (msg != null) detail = "\n（DeepSeek 返回：" + msg + "）";
            if (status == 401) return "API Key 不对。右键点悬浮球 →「设置 DeepSeek API Key…」重新填一次。" + detail;
            if (status == 402) return "DeepSeek 账户余额不足，去 platform.deepseek.com 充值后再问。" + detail;
            if (status == 429) return "问得太快，被 DeepSeek 限流了，等几秒再问。" + detail;
            if (status >= 500) return "DeepSeek 服务器现在出了问题（" + status + "），过一会儿再试。" + detail;
            return "请求没成功（状态码 " + status + "）。" + detail;
        }

        async void Ask(string question, string key)
        {
            if (showingWelcome)            // 第一次的使用说明，开始提问就收起
            {
                showingWelcome = false;
                answerBox.Clear();
                answerStart = 0;
            }

            // 上一问还没答完就问了下一句：答了多少记多少。
            if (liveResponse != null) { try { liveResponse.Dispose(); } catch { } liveResponse = null; }
            if (currentQuestion != null)
            {
                if (Answer.Length == 0) SetAnswer("（没等到回答）", Theme.Secondary);
                else Remember(currentQuestion, Answer, null);
            }

            int turn = ++turnId;
            if (answerBox.TextLength > 0) Append("\n\n", answerFont, Theme.Fg);
            questionStart = answerBox.TextLength;
            Append(question + "\n", questionFont, Theme.Secondary);
            answerStart = answerBox.TextLength;
            currentQuestion = question;
            Answer = "";
            userScrolled = false;
            input.Clear();
            SetPlaceholder(Config.FollowPlaceholder);
            SetAnswer("…", Theme.Secondary);

            List<object> messages = new List<object>();
            messages.Add(new Dictionary<string, object> { { "role", "system" }, { "content", Config.SystemPrompt } });
            foreach (Dictionary<string, object> m in history) messages.Add(m);
            messages.Add(new Dictionary<string, object> { { "role", "latest_reminder" }, { "content", TodayReminder() } });
            messages.Add(new Dictionary<string, object> { { "role", "user" }, { "content", question } });

            Dictionary<string, object> body = new Dictionary<string, object>
            {
                { "model", Config.Model },
                { "stream", true },
                { "thinking", new Dictionary<string, object> { { "type", "disabled" } } },
                // 让模型自己决定要不要搜索、要不要读用户贴的链接
                { "tools", new object[] {
                    new Dictionary<string, object> { { "type", "deepseek_web_search" } },
                    new Dictionary<string, object> { { "type", "deepseek_read_url" } } } },
                { "messages", messages }
            };

            try
            {
                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, Config.ApiUrl);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                req.Content = new StringContent(Json.Write(body), Encoding.UTF8, "application/json");

                HttpResponseMessage resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                if (turn != turnId) { resp.Dispose(); return; }
                liveResponse = resp;

                if (!resp.IsSuccessStatusCode)
                {
                    string raw = await resp.Content.ReadAsStringAsync();
                    if (turn != turnId) return;
                    currentQuestion = null;
                    SetAnswer(FriendlyError((int)resp.StatusCode, raw), Theme.Secondary);
                    return;
                }

                object toolCalls = null;
                IList annotations = null;
                string streamError = null;

                using (Stream stream = await resp.Content.ReadAsStreamAsync())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string line;
                    while ((line = await reader.ReadLineAsync()) != null)
                    {
                        if (turn != turnId) return;
                        if (!line.StartsWith("data:")) continue;
                        string payload = line.Substring(5).Trim();
                        if (payload == "[DONE]") break;
                        Dictionary<string, object> obj = Json.Read(payload);
                        if (obj == null) continue;
                        object err = Json.Get(obj, "error");
                        if (err != null)                // 答到一半出错
                        {
                            streamError = Json.Str(err, "message") ?? "回答中断了";
                            break;
                        }
                        IList choices = Json.List(Json.Get(obj, "choices"));
                        if (choices == null || choices.Count == 0) continue;
                        object choice = choices[0];

                        if (Answer.Length == 0)
                        {
                            string progress = ProgressText(Json.Get(choice, "server_tool_event"));
                            if (progress != null) SetAnswer(progress, Theme.Secondary);
                        }
                        object delta = Json.Get(choice, "delta");
                        if (delta == null) continue;
                        object calls = Json.Get(delta, "server_tool_calls");
                        if (calls != null) toolCalls = calls;
                        IList ann = Json.List(Json.Get(delta, "annotations"));
                        if (ann != null) annotations = ann;
                        string piece = Json.Str(delta, "content");
                        if (string.IsNullOrEmpty(piece)) continue;
                        if (Answer.Length == 0)
                        {
                            Answer = piece;
                            SetAnswer(piece, Theme.Fg);
                        }
                        else
                        {
                            Answer += piece;
                            Append(piece, answerFont, Theme.Fg);
                            Fit();
                        }
                    }
                }
                if (turn != turnId) return;
                liveResponse = null;
                currentQuestion = null;
                if (Answer.Length == 0)
                {
                    SetAnswer(streamError != null ? "DeepSeek 没答完：" + streamError : "没有收到回答，再问一次试试。", Theme.Secondary);
                }
                else
                {
                    Remember(question, Answer, toolCalls);
                    LinkifyAnswer();
                    AppendSources(annotations);
                    Relayout(answerBox.Height);
                }
            }
            catch (Exception ex)
            {
                if (turn != turnId) return;     // 是自己取消的，不用提示
                liveResponse = null;
                currentQuestion = null;
                string reason = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                if (Answer.Length == 0) SetAnswer("没连上 DeepSeek：" + reason, Theme.Secondary);
            }
        }

#if DEBUG
        public string DebugState()
        {
            return "visible=" + Visible + " bounds=" + Bounds + " historyCount=" + history.Count +
                   "\n---- 文字区 ----\n" + answerBox.Text.Replace("​", "") + "\n---- 当前回答 ----\n" + Answer;
        }
#endif
    }

    // ---------- 入口 ----------

    static class Program
    {
        public static void Log(string text)
        {
#if DEBUG
            Console.Error.WriteLine(text);
#endif
        }

        public static void OpenUrl(string url)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (Mutex mutex = new Mutex(true, "SuiKouWen.SingleInstance", out created))
            {
                if (!created) return;      // 已经在运行了
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                BubbleForm bubble = new BubbleForm();
                AskForm ask = new AskForm();
                ask.BubbleRect = delegate { return bubble.Circle; };
                bubble.Clicked = ask.Toggle;
                bubble.HotKey = ask.HotKeyPressed;
                bubble.Moved = ask.FollowBubble;
                bubble.MenuProvider = delegate
                {
                    ContextMenuStrip menu = new ContextMenuStrip();
                    menu.Items.Add("设置 DeepSeek API Key…", null, delegate { ask.PromptForKey(); });
                    ToolStripMenuItem auto = new ToolStripMenuItem("开机自动启动") { Checked = Settings.AutoStart };
                    auto.Click += delegate
                    {
                        try { Settings.AutoStart = !Settings.AutoStart; }
                        catch (Exception ex) { MessageBox.Show("没能改开机启动：" + ex.Message, "随口问"); }
                    };
                    menu.Items.Add(auto);
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add(new ToolStripMenuItem("随口问 " + Config.Version) { Enabled = false });
                    menu.Items.Add("退出随口问", null, delegate { Application.Exit(); });
                    return menu;
                };

                // 先建好小窗的句柄，异步回调才能回到界面线程
                IntPtr unused = ask.Handle;
                bubble.Show();

                if (KeyStore.Load() == null && Settings.GetInt("Welcomed", 0) == 0)
                {
                    Settings.SetInt("Welcomed", 1);
                    ask.ShowWelcome();
                }

#if DEBUG
                RunDebugHooks(args, bubble, ask);
#endif
                Application.Run();
                GC.KeepAlive(mutex);
            }
        }

#if DEBUG
        // 测试用：--ask "问题"、--ask2 "追问"（4 秒后）、--shot 路径（截全屏并写出状态）、--shot-delay 秒、--exit
        static void RunDebugHooks(string[] args, BubbleForm bubble, AskForm ask)
        {
            Func<string, string> arg = delegate (string name)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            };
            string q1 = arg("--ask"), q2 = arg("--ask2"), shot = arg("--shot");
            int delay = int.Parse(arg("--shot-delay") ?? "8");

            if (q1 != null) { ask.ShowPanel(); ask.SubmitText(q1); }
            if (q2 != null)
            {
                System.Windows.Forms.Timer t2 = new System.Windows.Forms.Timer { Interval = 4000 };
                t2.Tick += delegate { t2.Stop(); ask.SubmitText(q2); };
                t2.Start();
            }
            if (shot != null)
            {
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = delay * 1000 };
                t.Tick += delegate
                {
                    t.Stop();
                    try
                    {
                        Rectangle r = Screen.PrimaryScreen.Bounds;
                        using (Bitmap bmp = new Bitmap(r.Width, r.Height))
                        {
                            using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                            bmp.Save(shot + ".png", ImageFormat.Png);
                        }
                    }
                    catch (Exception ex) { File.WriteAllText(shot + ".shot-error.txt", ex.ToString()); }
                    File.WriteAllText(shot + ".txt",
                        "os=" + Environment.OSVersion + " win11=" + Theme.IsWin11 + " dark=" + Theme.Dark + " scale=" + Theme.Scale +
                        "\nbubble=" + bubble.Circle + "\n" + ask.DebugState(), Encoding.UTF8);
                    if (Array.IndexOf(args, "--exit") >= 0) Application.Exit();
                };
                t.Start();
            }
        }
#endif
    }
}
