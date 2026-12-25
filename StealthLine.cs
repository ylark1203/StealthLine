using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

// 程序集版本信息：任务管理器"进程"选项卡优先显示文件描述（FileDescription），
// 没有版本信息时会退而显示窗口标题——即伪装的随机错误码标题，看起来像一串
// 可疑的乱码。提供平淡无奇的描述后，任务管理器中显示为正常的系统进程风格名称。
[assembly: AssemblyTitle("Windows 服务主进程")]
[assembly: AssemblyDescription("Windows 服务主进程")]
[assembly: AssemblyProduct("Microsoft® Windows® Operating System")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace StealthLine
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ReaderForm());
        }
    }

    /// <summary>StealthLine（一线潜伏）主窗口</summary>
    class ReaderForm : Form
    {
        private const int VISIBLE_MARGIN_X = 12;   // 左右边距
        private const int VISIBLE_MARGIN_Y = 1;    // 上下边距：仅 1 像素，窗口紧贴单行文字
        private const int RESIZE_EDGE = 6;         // 无边框时左右可拉扯宽度(像素)
        private const int MIN_FONT_SIZE = 8;       // 字号下限（防止窗口被压成细缝）
        private const int MAX_FONT_SIZE = 80;
        // 透明模式键控色：用作窗口背景键控色的专用颜色（文字颜色几乎不可能选到它）
        private static readonly Color TRANSPARENT_KEY = Color.FromArgb(1, 1, 1);

        private const int WM_NCHITTEST = 0x84;
        private const int WM_HOTKEY = 0x0312;
        private const int GLOBAL_REVEAL_HOTKEY_ID = 0x4C52;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;
        private const int HTCLIENT = 1;
        private const int HTCAPTION = 2;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int WM_GETMINMAXINFO = 0x24;

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public Point ptReserved;
            public Point ptMaxSize;
            public Point ptMaxPosition;
            public Point ptMinTrackSize;
            public Point ptMaxTrackSize;
        }

        // ---- 透明模式（UpdateLayeredWindow 逐像素 alpha 合成） ----
        private const int WS_EX_LAYERED = 0x00080000;
        private const int ULW_ALPHA = 2;
        private const int AC_SRC_OVER = 0;
        private const int AC_SRC_ALPHA = 1;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_LBUTTONDBLCLK = 0x0203;
        private const int WM_CONTEXTMENU = 0x007B;
        private const int WM_SETCURSOR = 0x0020;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_DWMSENDICONICTHUMBNAIL = 0x0323;          // 任务栏索要缩略图
        private const int WM_DWMSENDICONICLIVEPREVIEWBITMAP = 0x0326;  // 任务栏索要实时预览
        private const int DWMWA_FORCE_ICONIC_REPRESENTATION = 7;       // 缩略图改为由窗口自绘
        private const int DWMWA_HAS_ICONIC_BITMAP = 10;
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_CAPTION = 0x00C00000;
        private const int WS_THICKFRAME = 0x00040000;
        private const int WS_MAXIMIZEBOX = 0x00010000;
        private const int WS_MINIMIZEBOX = 0x00020000;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref NativePoint pptDst,
            ref NativeSize psize, IntPtr hdcSrc, ref NativePoint pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow(); // 自动隐藏：判断前台窗口是否为本窗口
        [DllImport("shell32.dll")]
        private static extern int Shell_NotifyIconGetRect(ref TrayNotifyIcon identifier, out TrayNotifyRect rect); // 校验托盘图标是否真的注册成功
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATAW data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string message);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returnLength);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        private struct TrayNotifyIcon { public int Size; public IntPtr Handle; public uint Id; public Guid Item; }
        [StructLayout(LayoutKind.Sequential)]
        private struct TrayNotifyRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);
        private const int SW_SHOWNOACTIVATE = 4;
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        // ---- 任务栏缩略图（DWM 图标化）----
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetIconicThumbnail(IntPtr hwnd, IntPtr hbmp, int flags);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetIconicLivePreviewBitmap(IntPtr hwnd, IntPtr hbmp, ref NativePoint ptClient, int flags);
        [DllImport("dwmapi.dll")]
        private static extern int DwmInvalidateIconicBitmaps(IntPtr hwnd);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }

        // ULW 的 hdcSrc 必须是"兼容 DC 上的 32bpp DIB"（见 ComposeLayered 注释）
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        private readonly Button btnOpen;
        private string currentFile;

        // ---- 任务栏伪装标题（看起来像系统错误信息，不暴露阅读器身份）----
        private static readonly Random sysRng = new Random();
        private static readonly string[] SystemTitles = { "系统中断", "系统警告", "内存资源不足", "发生未知错误", "应用程序错误" };
        private static string FakeSystemTitle()
        {
            if (sysRng.Next(4) == 0)
                return "错误 0x" + (0x10000000 + sysRng.Next(0x0FFFFFFF)).ToString("X8"); // 随机错误码
            return SystemTitles[sysRng.Next(SystemTitles.Length)];
        }

        private List<string> logicalLines = new List<string>();          // 文档逻辑行
        private List<List<string>> wrapCache = new List<List<string>>(); // 懒折行缓存（null=尚未折行）
        private int logIdx;   // 当前所在逻辑行
        private int inner;    // 当前逻辑行内的可视行偏移
        private int lastLayoutWidth = -1;

        private Font displayFont;
        private Color backColor;
        private Color foreColor;
        private bool transparent; // 背景透明（悬浮文字模式）
        private Rectangle btnRect; // 透明模式下的自绘"选择文件"按钮区域
        private Point dragStart;    // 透明模式无文档时：按住按钮拖动窗口的起始点
        private bool btnDown, dragging;
        private static readonly StringFormat SfNoWrap = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.NoClip);

        /// <summary>
        /// 纯白或接近纯白的细字在深色底上使用灰阶抗锯齿时容易显得发虚，
        /// 尤其是中文的相邻笔画会连在一起。此时改用按像素对齐的字形；
        /// 其他颜色仍保留 ClearType 的平滑显示。
        /// </summary>
        private static void SetTextRenderingMode(Graphics g, Color color, bool layered)
        {
            // 分层窗口需要保留字形边缘的 alpha；白字若用单像素栅格化会产生明显颗粒感。
            if (layered)
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            else if (color.A < 255)
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            else if (color.R >= 245 && color.G >= 245 && color.B >= 245)
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            else
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        /// <summary>透明模式 + 尚未打开文档 → 需要自绘"选择文件"按钮</summary>
        private bool ShowingButton { get { return transparent && currentFile == null; } }

        // 阅读进度记忆：上次阅读的文件与所在逻辑行
        private string lastFile = "";
        private int lastLine;
        private string lastFileFingerprint = "";
        // 书架只保存用户明确加入的书籍；每本书分别记忆最后阅读到的逻辑行。
        private List<ShelfBook> shelfBooks = new List<ShelfBook>();
        // 窗口位置记忆：上次关闭时的窗口位置
        private int savedPosX, savedPosY;
        private bool hasSavedPos;
        private readonly System.Windows.Forms.Timer saveTimer; // 停止翻行 0.8 秒后自动保存进度

        private bool titleBarHidden;
        private ContextMenuStrip menu;

        // ---- 任务栏停靠 ----
        private readonly System.Windows.Forms.Timer taskbarDockTimer;
        private bool taskbarDocked;
        private bool dockPreviousTitleBarHidden;
        private bool dockPreviousTopMost;
        private Rectangle dockRestoreBounds;
        private bool hasDockRestoreBounds;
        private bool topMostEnabled;
        // 自由拖动到任务栏时临时置顶，离开任务栏后恢复用户原来的置顶设置。
        private bool taskbarAutoTopMost;
        // ---- 失焦/鼠标离开自动隐藏 ----
        private bool autoHideOn;              // 自动隐藏开关（默认关闭）
        private int autoHideSeconds;          // 旧版本“鼠标离开 N 秒隐藏”的秒数（仅保留配置兼容，不再使用）
        private int modalDepth;               // >0 表示菜单/对话框打开中，暂停自动隐藏
        private bool hiddenByAuto;            // 当前是否处于自动隐藏状态
        private bool isClosing;               // 正在关闭窗口：关闭期间禁止再触发自动隐藏/托盘重建
        private DateTime autoHideSuppressUntil; // 启动/唤回后的短暂宽限期，期间不隐藏
        private Rectangle autoHideRevealBounds; // 隐藏前保存的命中区域，避免 Hide 后 Bounds 判断失效
        private bool globalRevealHotKeyRegistered;

        // ---- 托盘图标（直接用 Shell_NotifyIcon：能拿到注册结果与错误码，便于排查“托盘里没有图标”）----
        private const int WM_TRAYICON = 0x8001;   // WM_APP + 1：托盘图标回调消息
        private const int TRAY_ICON_ID = 1;
        private const int NIM_ADD = 0;
        private const int NIM_MODIFY = 1;
        private const int NIM_DELETE = 2;
        private const int NIM_SETVERSION = 4;
        private const int NIF_MESSAGE = 0x01;
        private const int NIF_ICON = 0x02;
        private const int NIF_TIP = 0x04;
        private const int NIF_STATE = 0x08;
        private const int NIS_HIDDEN = 0x01;
        private const uint NOTIFYICON_VERSION_4 = 4;
        private const int NIN_SELECT = 0x0400;      // WM_USER + 0：键盘/辅助功能选中托盘图标
        private const int NIN_KEYSELECT = 0x0401;   // WM_USER + 1：键盘按键选中托盘图标
        private const int WM_NULL = 0x0000;
        private const int VK_SPACE = 0x20;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATAW
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public int uFlags;
            public int uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState;
            public int dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public int uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public int dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        private Icon trayIconImage;         // 托盘图标对象要一直持有，避免被回收后图标变空白
        private ContextMenuStrip trayMenu;  // 托盘右键菜单
        private bool trayIconAdded;         // 当前是否已注册进通知区域
        private int taskbarCreatedMsg;      // explorer 重启后系统广播的消息
        private System.Windows.Forms.Timer trayVerifyTimer;
        private int trayVerifyRetries;

        /// <summary>把托盘图标注册进通知区域；失败时把 Win32 错误码写进日志。</summary>
        private void AddTrayIcon()
        {
            if (isClosing || IsDisposed || Disposing) return;
            if (trayIconAdded || !IsHandleCreated || trayIconImage == null) return;
            IntPtr hIcon;
            try { hIcon = trayIconImage.Handle; }
            catch { trayIconImage = null; return; } // 图标已释放（如关闭阶段）则不再注册
            var data = new NOTIFYICONDATAW();
            data.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW));
            data.hWnd = Handle;
            data.uID = TRAY_ICON_ID;
            data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            data.uCallbackMessage = WM_TRAYICON;
            data.hIcon = hIcon;
            data.szTip = "StealthLine";
            bool ok = Shell_NotifyIcon(NIM_ADD, ref data);
            int err = Marshal.GetLastWin32Error();
            if (ok)
            {
                // 收进任务栏 ^ 隐藏托盘（隐藏的图标折叠面板）内显示，不铺在任务栏可见区域。
                // 注意：必须 dwState=0、dwStateMask=NIS_HIDDEN 清除隐藏标记；
                // 若 dwState 设为 1 会把按钮本身置成 TBSTATE_HIDDEN（在折叠面板里也看不见）。
                data.uFlags = NIF_STATE;
                data.dwState = 0;
                data.dwStateMask = NIS_HIDDEN;
                Shell_NotifyIcon(NIM_MODIFY, ref data);

                data.uVersion = (int)NOTIFYICON_VERSION_4;
                Shell_NotifyIcon(NIM_SETVERSION, ref data);
                trayIconAdded = true;
                LogLine("托盘图标注册: ok=True hwnd=" + Handle);
            }
            else
            {
                string extra = err == 5
                    ? "（UIPI 拒绝跨完整性消息：当前进程完整性=" + IntegrityLevelName() + "，低于 explorer 的普通级别，请复制到桌面等普通目录后双击启动）"
                    : "";
                LogLine("托盘图标注册: ok=False win32Error=" + err + " hwnd=" + Handle + extra);
            }
        }

        /// <summary>
        /// 确保托盘图标已注册到通知区域并安排一次复查。
        /// 开启“失焦时自动隐藏”和实际进入隐藏前都会调用，保证隐藏后在任务栏 ^ 隐藏托盘里能找到图标。
        /// </summary>
        private void EnsureTrayIcon()
        {
            trayVerifyRetries = 0;
            if (!trayIconAdded) AddTrayIcon();
            ScheduleTrayVerify();
        }

        /// <summary>查询当前托盘图标在通知区域（含 ^ 隐藏托盘）中的屏幕矩形。</summary>
        private bool TryGetTrayRect(out TrayNotifyRect rect)
        {
            rect = new TrayNotifyRect();
            if (!trayIconAdded || !IsHandleCreated) return false;
            TrayNotifyIcon identifier = new TrayNotifyIcon();
            identifier.Size = Marshal.SizeOf(typeof(TrayNotifyIcon));
            identifier.Handle = Handle;
            identifier.Id = TRAY_ICON_ID;
            int hr = Shell_NotifyIconGetRect(ref identifier, out rect);
            return hr == 0 && rect.Right > rect.Left && rect.Bottom > rect.Top;
        }

        /// <summary>查询 Shell_NotifyIconGetRect 的原始 HRESULT（S_OK=0 可见区，S_FALSE=1 位于 ^ 隐藏托盘，负数=未注册）。</summary>
        private int GetTrayNotifyHr(out TrayNotifyRect rect)
        {
            rect = new TrayNotifyRect();
            if (!trayIconAdded || !IsHandleCreated) return unchecked((int)0x80004005);
            TrayNotifyIcon identifier = new TrayNotifyIcon();
            identifier.Size = Marshal.SizeOf(typeof(TrayNotifyIcon));
            identifier.Handle = Handle;
            identifier.Id = TRAY_ICON_ID;
            return Shell_NotifyIconGetRect(ref identifier, out rect);
        }

        /// <summary>从通知区域移除托盘图标（窗口句柄销毁前必须移除，否则会残留）。</summary>
        private void RemoveTrayIcon()
        {
            if (!trayIconAdded || !IsHandleCreated) { trayIconAdded = false; return; }
            var data = new NOTIFYICONDATAW();
            data.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW));
            data.hWnd = Handle;
            data.uID = TRAY_ICON_ID;
            Shell_NotifyIcon(NIM_DELETE, ref data);
            trayIconAdded = false;
        }

        /// <summary>
        /// 注册后用 Shell_NotifyIconGetRect 复查一次：某些环境下第一次注册会静默失败
        /// （刚登录、explorer 重启等），重试几次即可稳定。
        /// </summary>
        private void ScheduleTrayVerify()
        {
            if (trayVerifyTimer != null) { trayVerifyTimer.Stop(); trayVerifyTimer.Dispose(); }
            trayVerifyTimer = new System.Windows.Forms.Timer();
            trayVerifyTimer.Interval = 1200;
            trayVerifyTimer.Tick += delegate
            {
                trayVerifyTimer.Stop();
                trayVerifyTimer.Dispose();
                trayVerifyTimer = null;
                if (!IsHandleCreated) return;
                TrayNotifyRect rect;
                int hr = GetTrayNotifyHr(out rect);
                // hr=0(S_OK) 表示在可见通知区，hr=1(S_FALSE) 表示在 ^ 隐藏托盘内，均为正常存在；
                // 只有 hr<0（如 E_FAIL 0x80004005）才说明真的没注册上，需要重试。
                bool found = hr >= 0;
                LogLine("托盘图标复查: hr=0x" + hr.ToString("X8") + " found=" + found
                    + (found ? " rect=" + rect.Left + "," + rect.Top + "," + rect.Right + "," + rect.Bottom : ""));
                if (found)
                {
                    trayVerifyRetries = 0;
                }
                else if (trayVerifyRetries++ < 4)
                {
                    RemoveTrayIcon();
                    AddTrayIcon();
                    ScheduleTrayVerify();
                }
            };
            trayVerifyTimer.Start();
        }

        private void trayIconVerifyRetriesReset()
        {
            trayVerifyRetries = 0;
        }

        /// <summary>
        /// 读取当前进程的完整性级别（Low/Medium/High）。托盘图标注册失败（Win32 错误 5）
        /// 最常见的原因就是进程完整性低于 explorer：跨完整性发窗口消息会被 UIPI 拒绝。
        /// </summary>
        private static bool TryGetIntegrityRid(out int rid)
        {
            rid = -1;
            IntPtr token = IntPtr.Zero, buffer = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), 0x0008 /*TOKEN_QUERY*/, out token)) return false;
                int size;
                GetTokenInformation(token, 25 /*TokenIntegrityLevel*/, IntPtr.Zero, 0, out size);
                if (size <= 0) return false;
                buffer = Marshal.AllocHGlobal(size);
                if (!GetTokenInformation(token, 25, buffer, size, out size)) return false;
                IntPtr sid = Marshal.ReadIntPtr(buffer);
                int count = Marshal.ReadByte(sid, 1);
                rid = Marshal.ReadInt32(sid, 8 + (count - 1) * 4);
                return true;
            }
            catch { return false; }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }
        }

        private static string IntegrityLevelName()
        {
            int rid;
            if (!TryGetIntegrityRid(out rid)) return "未知";
            switch (rid)
            {
                case 0x0000: return "Untrusted";
                case 0x1000: return "Low（低完整性）";
                case 0x2000: return "Medium（普通）";
                case 0x3000: return "High（管理员）";
                case 0x4000: return "System";
                default: return "0x" + rid.ToString("X");
            }
        }

        /// <summary>当前进程是否低于 explorer 的普通完整性（低完整性下 Shell_NotifyIcon 会被 UIPI 拒绝，返回错误 5）。</summary>
        private static bool IsBelowMediumIntegrity()
        {
            int rid;
            return TryGetIntegrityRid(out rid) && rid >= 0 && rid < 0x2000;
        }

        /// <summary>把诊断信息写到程序目录下的 StealthLine.log（配置目录可能不可写，这里一定能写）。</summary>
        private static void LogLine(string message)
        {
            try
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                if (string.IsNullOrEmpty(dir)) return;
                string path = Path.Combine(dir, "StealthLine.log");
                FileInfo info = new FileInfo(path);
                if (info.Exists && info.Length > 64 * 1024) info.Delete();
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + message + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
        // ---- 自动跳转（定时自动向下翻行） ----
        private readonly System.Windows.Forms.Timer autoJumpTimer; // 到点自动跳下一可视行
        private bool autoJumpOn;              // 自动跳转开关（默认关闭）
        private int autoJumpSeconds;          // 跳转间隔（秒），0=尚未设置

        // ---- 配置读写 ----
        // 首选用户配置（%APPDATA%\StealthLine\config.ini）；当它所在目录存在却写不进去时，
        // 退而使用程序所在目录的 StealthLine.config.ini（同一份文件下次启动仍读得回来）。
        // 以前只写 %APPDATA%，失败又被 catch 静默吞掉，表现为“设置改了、重启又变回去”。
        private static string PrimaryConfigPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StealthLine", "config.ini"); }
        }

        private static string PortableConfigPath
        {
            get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "StealthLine.config.ini"); }
        }

        // 旧版（LineReader 时期）的配置路径，仅在首次启动且新配置尚不存在时用于自动迁移
        private static string LegacyPrimaryConfigPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LineReader", "config.ini"); }
        }

        private static string LegacyPortableConfigPath
        {
            get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "LineReader.config.ini"); }
        }

        /// <summary>本次运行中已确认写入成功的配置文件（空串表示尚未确定）</summary>
        private static string workingConfigPath = "";

        /// <summary>
        /// 读取配置时使用的文件：本次已写入的那个优先；否则两份都存在时取“较新”的一份
        /// （避免程序目录里遗留的旧配置把用户目录里的新配置盖掉），只有一份就用那份。
        /// </summary>
        private static string ReadConfigPath()
        {
            if (workingConfigPath.Length > 0 && File.Exists(workingConfigPath)) return workingConfigPath;
            string primary = PrimaryConfigPath;
            string portable = PortableConfigPath;
            DateTime primaryTime = DateTime.MinValue, portableTime = DateTime.MinValue;
            bool hasPrimary = false, hasPortable = false;
            try { FileInfo f = new FileInfo(primary); hasPrimary = f.Exists; if (hasPrimary) primaryTime = f.LastWriteTimeUtc; } catch { }
            try { FileInfo f = new FileInfo(portable); hasPortable = f.Exists; if (hasPortable) portableTime = f.LastWriteTimeUtc; } catch { }
            if (hasPrimary && hasPortable) return portableTime > primaryTime ? portable : primary;
            if (hasPortable) return portable;
            return primary;
        }

        /// <summary>
        /// 写入配置：先写同目录临时文件再整体替换，避免写一半损坏已有配置。
        /// 返回空串表示成功；否则返回失败原因，由调用方提示用户。
        /// </summary>
        private static string SaveConfigFile(string content)
        {
            string primary = PrimaryConfigPath;
            string error = "";
            if (WriteConfigTo(primary, content, out error))
            {
                workingConfigPath = primary;
                // 主配置已是最新，清掉程序目录里可能遗留的旧配置，避免两份配置并存造成困惑
                try { string portableOld = PortableConfigPath; if (File.Exists(portableOld)) File.Delete(portableOld); } catch { }
                return "";
            }
            if (string.IsNullOrEmpty(error)) return ""; // 目录不存在且无法创建：未做任何尝试
            string portable = PortableConfigPath;
            if (string.Equals(portable, primary, StringComparison.OrdinalIgnoreCase)) return error;
            string portableError;
            if (WriteConfigTo(portable, content, out portableError))
            {
                workingConfigPath = portable;
                return "";
            }
            return primary + "：" + error + "；" + portable + "：" + portableError;
        }

        /// <summary>把内容写入指定路径；目录存在但不可写时返回 false 并给出原因</summary>
        private static bool WriteConfigTo(string target, string content, out string error)
        {
            error = "";
            string tmp = "";
            try
            {
                string dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                tmp = target + ".tmp";
                File.WriteAllText(tmp, content, Encoding.UTF8);
                if (File.Exists(target))
                {
                    try { File.SetAttributes(target, FileAttributes.Normal); } catch { }
                    File.Delete(target);
                }
                File.Move(tmp, target);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                try { if (tmp.Length > 0 && File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        public ReaderForm()
        {
            LoadSettings();

            if (taskbarDocked)
            {
                // 从配置恢复时，停靠模式必须先切换成无边框/置顶，再等待任务栏句柄可用。
                titleBarHidden = true;
                FormBorderStyle = FormBorderStyle.None;
                TopMost = true;
            }

            Text = FakeSystemTitle(); // 任务栏伪装成系统错误信息，不暴露阅读器身份
            // Alt+Tab/标题栏图标：直接使用系统自带的"错误"图标（红色圆形白叉），
            // 与伪装的错误标题呼应；运行时从当前系统动态获取，外观随系统版本变化，
            // 在不同 Windows 版本上都与该版本的真实系统错误图标一致
            try { Icon = SystemIcons.Error; }
            catch { Icon = SystemIcons.Application; }
            // 任务栏不显示本软件图标：窗口只驻留系统托盘，
            // 通过托盘图标左键或 Ctrl+Alt+R 全局快捷键唤回
            ShowInTaskbar = false;
            InitTrayIcon();
            StartPosition = FormStartPosition.CenterScreen;
            if (hasSavedPos)
            {
                // 恢复上次关闭时的窗口位置；若该位置已不在任何屏幕工作区内
                // （比如外接显示器被拔掉），则保持居中，避免窗口“消失”在屏幕外
                Rectangle r = new Rectangle(savedPosX, savedPosY, 100, 40);
                foreach (Screen s in Screen.AllScreens)
                {
                    if (s.WorkingArea.IntersectsWith(r))
                    {
                        StartPosition = FormStartPosition.Manual;
                        Location = new Point(savedPosX, savedPosY);
                        break;
                    }
                }
            }
            DoubleBuffered = true;
            KeyPreview = true;
            AllowDrop = true;
            BackColor = transparent ? TRANSPARENT_KEY : backColor;
            if (transparent)
            {
                // 分层窗口不渲染子控件，"选择文件"按钮改为自绘；固定无边框
                titleBarHidden = true;
                FormBorderStyle = FormBorderStyle.None;
            }
            else if (titleBarHidden)
            {
                // 上次退出时是“隐藏标题栏”状态：启动就按无边框创建，避免先带边框再切换导致尺寸跳动
                FormBorderStyle = FormBorderStyle.None;
            }

            btnOpen = new Button();
            btnOpen.Text = "选择文件";
            btnOpen.Size = new Size(132, 38);
            btnOpen.Font = new Font("微软雅黑", 11f);
            btnOpen.FlatStyle = FlatStyle.Flat;
            btnOpen.Click += delegate { ChooseFile(); };
            if (transparent) btnOpen.Visible = false; // 分层窗口不渲染子控件
            Controls.Add(btnOpen);

            ResizeEnd += delegate
            {
                ReapplyHeight();
                RefreshContent();
            };

            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;
            FormClosing += delegate { isClosing = true; };
            FormClosed += delegate
            {
                isClosing = true;
                if (trayVerifyTimer != null) { trayVerifyTimer.Stop(); trayVerifyTimer.Dispose(); trayVerifyTimer = null; }
                RemoveTrayIcon();                       // 否则托盘图标会残留
                if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; }
                if (trayIconImage != null) { trayIconImage.Dispose(); trayIconImage = null; }
                SaveSettings();
            };

            BuildMenu();

            // 初始尺寸：宽度可调，高度由字号决定（放在最后，避免触发 Resize 时字段未初始化）
            ClientSize = new Size(720, DesiredClientHeight());
            CenterButton();

            saveTimer = new System.Windows.Forms.Timer();
            saveTimer.Interval = 800;
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveSettings(); };

            autoJumpTimer = new System.Windows.Forms.Timer();
            autoJumpTimer.Tick += delegate
            {
                if (WindowState == FormWindowState.Minimized) return; // 最小化时不翻行
                MoveVisual(1);
            };
            if (autoJumpOn && autoJumpSeconds > 0)
            {
                autoJumpTimer.Interval = autoJumpSeconds * 1000;
                autoJumpTimer.Start();
            }



            // WinForms Timer 在窗口 Hide 后在不同系统/窗口样式下可能不再稳定触发，
            // 用独立线程定时器只负责检测隐藏窗口原位置的鼠标进入事件。

            taskbarDockTimer = new System.Windows.Forms.Timer();
            taskbarDockTimer.Interval = 1000;
            taskbarDockTimer.Tick += delegate { if (taskbarDocked) ApplyTaskbarDockPosition(); };
            if (taskbarDocked) taskbarDockTimer.Start();

            RestoreProgress(); // 自动恢复上次阅读的文档与位置
        }

        // ---------------- 尺寸与布局 ----------------

        /// <summary>单行文字的显示高度（由字号决定）</summary>
        private int TextHeight()
        {
            return TextRenderer.MeasureText("H中文g", displayFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Height;
        }

        /// <summary>
        /// 窗口内容区高度：
        /// 未选择文档时 = 常规按钮窗口高度（否则 27px 高的窗口会裁切按钮，几乎看不见）；
        /// 读入文档后 = 文字高度 + 2 像素（最多比字号大 1~2 像素，只显示一行）
        /// </summary>
        private int DesiredClientHeight()
        {
            if (currentFile == null) return 150;
            return TextHeight() + 2 * VISIBLE_MARGIN_Y;
        }

        /// <summary>重新把窗口总高度设为“由字号决定”的高度（宽度保持用户拉出的宽度）</summary>
        private void ReapplyHeight()
        {
            int nc = Height - ClientSize.Height; // 边框/标题栏占用的非客户区高度
            int h = DesiredClientHeight() + nc;
            if (Height != h) Height = h;
        }

        private void CenterButton()
        {
            if (btnOpen == null) return; // 构造过程中 ClientSize 尚未建立按钮时跳过
            btnOpen.Left = Math.Max(8, (ClientSize.Width - btnOpen.Width) / 2);
            btnOpen.Top = Math.Max(8, (ClientSize.Height - btnOpen.Height) / 2);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            CenterButton();
            if (WindowState == FormWindowState.Minimized) return;
            int w = LayoutWidth();
            if (w != lastLayoutWidth)
            {
                lastLayoutWidth = w;
                if (logicalLines.Count > 0)
                {
                    InvalidateWraps(); // 宽度变化：旧折行全部失效，绘制时按需重折
                    ClampInner();
                }
            }
            RefreshContent();
            InvalidateThumbnail();
            UpdateTaskbarAutoTopMost();
        }

        /// <summary>
        /// 刷新画面。透明模式的分层窗口（WS_EX_LAYERED）收不到 WM_PAINT，
        /// 因此任何内容变化都直接整体重合成到 UpdateLayeredWindow；
        /// 普通模式走正常的 WM_PAINT 重绘。
        /// </summary>
        private void RefreshContent()
        {
            if (transparent) { ComposeLayered(); return; }
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 启动后 1.5 秒内不响应“失焦隐藏”：窗口刚出现时系统焦点可能还在别的窗口上，
            // 否则程序刚启动就会立刻把自己藏起来，看起来像“打不开”。
            autoHideSuppressUntil = DateTime.UtcNow.AddMilliseconds(1500);
            // 托盘图标有时在“主窗口首次显示之前”注册不到通知区域：显示后补注册并复查
            EnsureTrayIcon();
            if (taskbarDocked) ApplyTaskbarDockPosition();
            if (transparent)
            {
                // 分层窗口没有 WM_PAINT：首次显示时直接合成；
                // 但窗口显示动画期间提交的层可能被 DWM 丢弃（内容要过好几秒才出现），
                // 动画结束后再补一次合成确保内容立即可见
                ComposeLayered();
                var t = new System.Windows.Forms.Timer();
                t.Interval = 400;
                t.Tick += delegate { t.Stop(); t.Dispose(); ComposeLayered(); };
                t.Start();
            }
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (transparent && IsHandleCreated) ComposeLayered(); // 移动后按新位置重新合成
            UpdateTaskbarAutoTopMost();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (isClosing || IsDisposed || Disposing) return;
            // 全局唤回快捷键：窗口隐藏且失焦时仍可收到 WM_HOTKEY。
            globalRevealHotKeyRegistered = RegisterHotKey(Handle, GLOBAL_REVEAL_HOTKEY_ID,
                MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.R);
            if (transparent)
            {
                // 声明"图标化表示"：分层窗口（UpdateLayeredWindow）无法被 DWM 自动捕获，
                // 任务栏需要缩略图时改由本窗口自绘（WM_DWMSENDICONICTHUMBNAIL）
                int v = 1;
                DwmSetWindowAttribute(Handle, DWMWA_FORCE_ICONIC_REPRESENTATION, ref v, sizeof(int));
                DwmSetWindowAttribute(Handle, DWMWA_HAS_ICONIC_BITMAP, ref v, sizeof(int));
            }
            AddTrayIcon(); // 托盘图标必须绑在窗口句柄上，句柄重建（如切换透明模式）后要重新注册
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            RemoveTrayIcon(); // 句柄销毁前先摘掉托盘图标，避免残留
            if (globalRevealHotKeyRegistered && IsHandleCreated)
            {
                UnregisterHotKey(Handle, GLOBAL_REVEAL_HOTKEY_ID);
                globalRevealHotKeyRegistered = false;
            }
            base.OnHandleDestroyed(e);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                if (transparent) cp.ExStyle |= WS_EX_LAYERED; // 分层窗口：逐像素 alpha
                if (titleBarHidden)
                {
                    // 创建时就直接无边框：WinForms 默认先按带标题栏创建再切换样式，
                    // 每次切换都会按隐形边框损失约 6px（尺寸漂移循环），
                    // 还会导致分层窗口的内容因尺寸反复跳动被 DWM 丢弃（画面时隐时现）。
                    cp.Style &= ~(WS_CAPTION | WS_THICKFRAME | WS_MAXIMIZEBOX | WS_MINIMIZEBOX);
                    cp.Style |= WS_POPUP;
                }
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (taskbarCreatedMsg != 0 && m.Msg == taskbarCreatedMsg)
            {
                // explorer 重启：通知区域被重建，托盘图标需要重新注册
                trayIconAdded = false;
                trayIconVerifyRetriesReset();
                AddTrayIcon();
                ScheduleTrayVerify();
                base.WndProc(ref m);
                return;
            }
            if (m.Msg == WM_TRAYICON)
            {
                HandleTrayMessage(m.LParam);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == GLOBAL_REVEAL_HOTKEY_ID)
            {
                RevealFromGlobalHotKey();
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_GETMINMAXINFO)
            {
                // 高度锁定：无论怎么拉，窗口高度只能等于“字号决定的高度”
                base.WndProc(ref m);
                MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(MINMAXINFO));
                int desired = DesiredClientHeight() + (Height - ClientSize.Height);
                mmi.ptMinTrackSize = new Point(220, desired);
                mmi.ptMaxTrackSize = new Point(short.MaxValue, desired);
                Marshal.StructureToPtr(mmi, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_NCHITTEST && titleBarHidden)
            {
                // 无边框时只有左右边缘算“边框”，其余一律保持 HTCLIENT：
                // 之前把文字区域报成 HTCAPTION 虽然能拖动窗口，但系统会把右键
                // 派发成 WM_NCRBUTTON* 并弹出标题栏系统菜单，应用自己的右键菜单
                // 永远出不来（也就没法再切回“显示标题栏”）。拖动改由下面的
                // WM_LBUTTONDOWN/WM_MOUSEMOVE 手动实现，右键菜单因此恢复正常。
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT)
                {
                    Point pt = PointToClient(Cursor.Position);
                    if (transparent && ShowingButton && btnRect.Contains(pt))
                        return; // 自绘“选择文件”按钮区域：保持 HTCLIENT 可点击
                    if (pt.X <= RESIZE_EDGE) m.Result = (IntPtr)HTLEFT;
                    else if (pt.X >= ClientSize.Width - RESIZE_EDGE) m.Result = (IntPtr)HTRIGHT;
                }
                return;
            }
            if (CanDragWindow())
            {
                // 按住文字回显区拖动窗口。透明模式（无边框、按钮自绘）与普通模式共用同一套逻辑，
                // 这样两种模式下右键都能弹出应用菜单，双击也能重新选择文件。
                if (m.Msg == WM_LBUTTONDOWN)
                {
                    dragStart = Cursor.Position;
                    dragging = false;
                    btnDown = true;
                    Capture = true;
                    m.Result = IntPtr.Zero;
                    return;
                }
                else if (m.Msg == WM_MOUSEMOVE && btnDown)
                {
                    Point cur = Cursor.Position;
                    if (!dragging && (Math.Abs(cur.X - dragStart.X) > 4 || Math.Abs(cur.Y - dragStart.Y) > 4))
                        dragging = true; // 移动超过阈值=拖动，否则视为点击
                    if (dragging)
                    {
                        Location = new Point(Left + cur.X - dragStart.X, Top + cur.Y - dragStart.Y);
                        dragStart = cur;
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
                else if (m.Msg == WM_LBUTTONUP && btnDown)
                {
                    if (ShowingButton && btnRect.Contains(PointToClient(Cursor.Position)) && !dragging)
                    { ChooseFile(); m.Result = IntPtr.Zero; return; }
                    dragging = false;
                    btnDown = false;
                    Capture = false;
                }
                else if (transparent && m.Msg == WM_SETCURSOR)
                {
                    Point pt = PointToClient(Cursor.Position);
                    if (ShowingButton && btnRect.Contains(pt))
                    {
                        Cursor.Current = Cursors.Hand;
                        m.Result = (IntPtr)1;
                        return;
                    }
                }
                else if (transparent && m.Msg == WM_DWMSENDICONICTHUMBNAIL)
                {
                    // 任务栏悬停索要缩略图：自绘当前阅读内容
                    RenderIconic(false, (int)(m.LParam.ToInt64() & 0xFFFF), (int)((m.LParam.ToInt64() >> 16) & 0xFFFF));
                    m.Result = IntPtr.Zero;
                    return;
                }
                else if (transparent && m.Msg == WM_DWMSENDICONICLIVEPREVIEWBITMAP)
                {
                    // 按住任务栏图标预览时索要实时预览：同样自绘
                    RenderIconic(true, (int)(m.LParam.ToInt64() & 0xFFFF), (int)((m.LParam.ToInt64() >> 16) & 0xFFFF));
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        /// <summary>
        /// 是否允许按住文字回显区拖动窗口：无边框（隐藏标题栏/透明模式）没有标题栏可拖，
        /// 整条文字带都要能按住拖动；有标题栏时也允许按住文字拖动（不必先隐藏标题栏）。
        /// </summary>
        private bool CanDragWindow()
        {
            return titleBarHidden || currentFile != null;
        }

        // ---------------- 懒折行与绘制 ----------------

        private int LayoutWidth()
        {
            return Math.Max(40, ClientSize.Width - 2 * VISIBLE_MARGIN_X);
        }

        private void InitWrapCache()
        {
            wrapCache = new List<List<string>>(logicalLines.Count);
            for (int i = 0; i < logicalLines.Count; i++) wrapCache.Add(null);
        }

        /// <summary>
        /// 把一行文本按当前宽度折成若干可视行。
        /// 文档段落常以空格、制表符或全角空格缩进；这些缩进只会改变屏幕上的起点，
        /// 因此在显示层统一去掉，保证每个段落和每个折行都从同一条左边界开始。
        /// </summary>
        private List<string> WrapLine(string text, int widthPx)
        {
            var result = new List<string>();
            text = RemoveLeadingIndent(text);
            if (text.Length == 0) { result.Add(""); return result; }

            if (text.Length > 2048)
            {
                // 超长行：先测每个字符宽度，再做前缀和切分（避免二分法过慢）
                int[] cw = new int[text.Length];
                for (int i = 0; i < text.Length; i++)
                    cw[i] = TextRenderer.MeasureText(text.Substring(i, 1), displayFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
                int start = 0, acc = 0;
                for (int i = 0; i < text.Length; i++)
                {
                    acc += cw[i];
                    if (acc > widthPx)
                    {
                        if (i > start) result.Add(text.Substring(start, i - start));
                        start = i; acc = cw[i];
                    }
                }
                if (start < text.Length) result.Add(text.Substring(start));
                return result;
            }

            int s0 = 0;
            while (s0 < text.Length)
            {
                int lo = 1, hi = text.Length - s0, best = 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2;
                    int w = TextRenderer.MeasureText(text.Substring(s0, mid), displayFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
                    if (w <= widthPx) { best = mid; lo = mid + 1; }
                    else hi = mid - 1;
                }
                result.Add(text.Substring(s0, best));
                s0 += best;
            }
            return result;
        }

        /// <summary>移除段落开头的普通空格、制表符和全角空格；正文内部空白保持不变。</summary>
        private static string RemoveLeadingIndent(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c != ' ' && c != '\t' && c != '\u3000') break;
                i++;
            }
            return i == 0 ? text : (i == text.Length ? "" : text.Substring(i));
        }

        /// <summary>取某逻辑行的可视折行（首次访问才折行并缓存）</summary>
        private List<string> GetWrapped(int i)
        {
            List<string> r = wrapCache[i];
            if (r == null)
            {
                r = WrapLine(logicalLines[i], LayoutWidth());
                wrapCache[i] = r;
            }
            return r;
        }

        private void InvalidateWraps()
        {
            for (int i = 0; i < wrapCache.Count; i++) wrapCache[i] = null;
        }

        private void ClampInner()
        {
            if (logicalLines.Count == 0) { logIdx = 0; inner = 0; return; }
            if (logIdx >= logicalLines.Count) logIdx = logicalLines.Count - 1;
            int c = GetWrapped(logIdx).Count;
            if (inner >= c) inner = Math.Max(0, c - 1);
        }

        /// <summary>按可视行移动 d 行（正=向下，负=向上），跨逻辑行时自动衔接</summary>
        private void MoveVisual(int d)
        {
            if (logicalLines.Count == 0) return;
            for (int k = 0; k < Math.Abs(d); k++)
            {
                if (d > 0)
                {
                    if (inner + 1 < GetWrapped(logIdx).Count) inner++;
                    else if (logIdx + 1 < logicalLines.Count) { logIdx++; inner = 0; }
                    else break;
                }
                else
                {
                    if (inner > 0) inner--;
                    else if (logIdx > 0) { logIdx--; inner = GetWrapped(logIdx).Count - 1; }
                    else break;
                }
            }
            RecordProgress();
            RefreshContent();
        }

        /// <summary>记录当前进度（所在逻辑行），并延时保存到配置</summary>
        private void RecordProgress()
        {
            lastLine = logIdx;
            UpdateShelfProgress();
            saveTimer.Stop();
            saveTimer.Start();
            InvalidateThumbnail();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (transparent) { ComposeLayered(); return; } // 透明模式：整体合成到分层窗口
            Graphics g = e.Graphics;
            g.Clear(backColor);

            if (btnOpen.Visible) return;

            Rectangle rect = new Rectangle(VISIBLE_MARGIN_X, VISIBLE_MARGIN_Y,
                ClientSize.Width - 2 * VISIBLE_MARGIN_X, Math.Max(1, ClientSize.Height - 2 * VISIBLE_MARGIN_Y));
            if (logicalLines.Count == 0)
            {
                Color emptyColor = Color.FromArgb(140, foreColor);
                SetTextRenderingMode(g, emptyColor, false);
                using (var br = new SolidBrush(emptyColor))
                    g.DrawString("（文档为空）", displayFont, br, rect, SfNoWrap);
                return;
            }

            // 单行显示：窗口只有一行高，只画当前可视行
            string s = GetWrapped(logIdx)[inner];
            if (s.Length > 0)
            {
                SetTextRenderingMode(g, foreColor, false);
                using (var br = new SolidBrush(foreColor))
                    g.DrawString(s, displayFont, br, rect, SfNoWrap);
            }
        }

        // ---------------- 透明模式：逐像素 alpha 合成 ----------------

        /// <summary>
        /// 把当前画面合成到 32 位 ARGB 位图并整体提交给分层窗口。
        /// 文字边缘带真实透明度，叠加到任何桌面背景上都不会产生描边/色块。
        /// </summary>
        private void ComposeLayered()
        {
            if (!IsHandleCreated) return;
            int w = Math.Max(1, ClientSize.Width);
            int h = Math.Max(1, ClientSize.Height);
            try
            {
                // UpdateLayeredWindow 要求 hdcSrc 是"兼容 DC 上的 32bpp DIB"。
                // GDI+ 的 Graphics.GetHdc() 返回的 DC 不满足该要求（实测提交后屏幕不显示），
                // 因此自建 DIB section，让 GDI+ 直接绘制到其内存，再经 memDc 提交。
                IntPtr memDc = CreateCompatibleDC(IntPtr.Zero);
                try
                {
                    BITMAPINFO bi = new BITMAPINFO();
                    bi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                    bi.bmiHeader.biWidth = w;
                    bi.bmiHeader.biHeight = -h; // top-down：bits 指向顶行，与 GDI+ 正 stride 一致
                    bi.bmiHeader.biPlanes = 1;
                    bi.bmiHeader.biBitCount = 32;
                    bi.bmiHeader.biCompression = 0; // BI_RGB
                    IntPtr bits;
                    IntPtr dib = CreateDIBSection(memDc, ref bi, 0, out bits, IntPtr.Zero, 0);
                    if (dib == IntPtr.Zero) return;
                    IntPtr oldBmp = SelectObject(memDc, dib);
                    try
                    {
                        // 提交给 UpdateLayeredWindow 的位图必须是“预乘 alpha”（AC_SRC_ALPHA 的约定），
                        // 否则 Windows 会把直通 ARGB 当成预乘值来混合：文字边缘偏亮、浅色文字被推向
                        // 白色，透明模式下看起来就像文字颜色改不动。Format32bppPArgb 让 GDI+ 直接
                        // 把绘制结果按预乘写进 DIB，无需额外换算。
                        using (var bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits))
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.Clear(Color.Transparent);
                            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                            // 整行填充 alpha=1 的底色：分层窗口 alpha=0 的像素点击会穿透到下层窗口，
                            // 文字笔画间隙全是 0 导致右键/拖动很难点中；alpha=1 视觉完全不可见
                            // （透明度 1/255），但使整行成为可命中的区域，右键菜单更好弹出。
                            using (var hit = new SolidBrush(Color.FromArgb(1, 0, 0, 0)))
                                g.FillRectangle(hit, 0, 0, w, h);
                            if (ShowingButton)
                            {
                                DrawLayeredButton(g);
                            }
                            else if (logicalLines.Count > 0)
                            {
                                string s = GetWrapped(logIdx)[inner];
                                if (s.Length > 0)
                                {
                                    SetTextRenderingMode(g, foreColor, true);
                                    using (var br = new SolidBrush(foreColor))
                                        g.DrawString(s, displayFont, br,
                                            new RectangleF(VISIBLE_MARGIN_X, VISIBLE_MARGIN_Y, w - 2 * VISIBLE_MARGIN_X, h - 2 * VISIBLE_MARGIN_Y), SfNoWrap);
                                }
                            }
                            else
                            {
                                Color emptyColor = Color.FromArgb(140, foreColor);
                                SetTextRenderingMode(g, emptyColor, true);
                                using (var br = new SolidBrush(emptyColor))
                                    g.DrawString("（文档为空）", displayFont, br,
                                        new RectangleF(VISIBLE_MARGIN_X, VISIBLE_MARGIN_Y, w - 2 * VISIBLE_MARGIN_X, h - 2 * VISIBLE_MARGIN_Y), SfNoWrap);
                            }
                        }

                        NativePoint dst = new NativePoint(); dst.X = Left; dst.Y = Top;
                        NativeSize size = new NativeSize(); size.X = w; size.Y = h;
                        NativePoint src = new NativePoint(); src.X = 0; src.Y = 0;
                        BLENDFUNCTION bf = new BLENDFUNCTION();
                        bf.BlendOp = AC_SRC_OVER;
                        bf.SourceConstantAlpha = 255;
                        bf.AlphaFormat = AC_SRC_ALPHA;
                        UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, memDc, ref src, 0, ref bf, ULW_ALPHA);
                    }
                    finally
                    {
                        SelectObject(memDc, oldBmp);
                        DeleteObject(dib);
                    }
                }
                finally { DeleteDC(memDc); }
            }
            catch (Exception) { }
        }

        /// <summary>透明模式下自绘"选择文件"按钮（分层窗口不渲染子控件）</summary>
        private void DrawLayeredButton(Graphics g)
        {
            int bw = 132, bh = 38;
            int bx = Math.Max(8, (ClientSize.Width - bw) / 2);
            int by = Math.Max(8, (ClientSize.Height - bh) / 2);
            btnRect = new Rectangle(bx, by, bw, bh);
            using (var br = new SolidBrush(Color.FromArgb(210, 24, 24, 28)))
                g.FillRectangle(br, btnRect);
            using (var pen = new Pen(Color.FromArgb(120, 222, 222, 222)))
                g.DrawRectangle(pen, btnRect.X, btnRect.Y, btnRect.Width - 1, btnRect.Height - 1);
            using (var br = new SolidBrush(foreColor))
            using (var fmt = new StringFormat())
            {
                fmt.Alignment = StringAlignment.Center;
                fmt.LineAlignment = StringAlignment.Center;
                g.DrawString("选择文件", btnOpen.Font, br, btnRect, fmt);
            }
        }

        // ---------------- 任务栏缩略图预览 ----------------

        /// <summary>内容变化时通知 DWM 重新索取缩略图（仅透明模式需要自绘）</summary>
        private void InvalidateThumbnail()
        {
            if (transparent && IsHandleCreated) DwmInvalidateIconicBitmaps(Handle);
        }

        /// <summary>
        /// 自绘任务栏缩略图 / 实时预览。分层窗口（UpdateLayeredWindow）无法被 DWM 自动捕获，
        /// 任务栏悬停时通常显示空白，因此由窗口按需自绘当前阅读内容：
        /// 把正在读的这一行按缩略图大小放大折行画出来，方便看清阅读位置。
        /// </summary>
        private void RenderIconic(bool livePreview, int maxW, int maxH)
        {
            try
            {
                int bw = Math.Max(80, Math.Min(maxW, 320));
                int bh = Math.Max(48, Math.Min(maxH, 180));
                using (var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(transparent ? Color.FromArgb(16, 16, 22) : backColor);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                    RectangleF area = new RectangleF(8, 5, bw - 16, bh - 10);
                    if (ShowingButton)
                    {
                        // 尚未选择文档：画一个放大的"选择文件"按钮
                        int btnW = Math.Min(bw - 24, 150), btnH = Math.Min(bh - 16, 44);
                        Rectangle r = new Rectangle((bw - btnW) / 2, (bh - btnH) / 2, btnW, btnH);
                        using (var br = new SolidBrush(Color.FromArgb(210, 24, 24, 28))) g.FillRectangle(br, r);
                        using (var pen = new Pen(Color.FromArgb(120, 222, 222, 222))) g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                        using (var br = new SolidBrush(foreColor))
                        using (var fmt = new StringFormat())
                        {
                            fmt.Alignment = StringAlignment.Center;
                            fmt.LineAlignment = StringAlignment.Center;
                            using (var f = new Font("微软雅黑", Math.Min(12f, bh / 4f)))
                                g.DrawString("选择文件", f, br, r, fmt);
                        }
                    }
                    else if (logicalLines.Count > 0)
                    {
                        string s = GetWrapped(logIdx)[inner]; // 正在读的这一行
                        if (s.Length == 0) return;
                        float scale = (bh * 0.8f) / Math.Max(1f, TextHeight());
                        using (var f = new Font(displayFont.FontFamily, Math.Max(6f, displayFont.SizeInPoints * scale), displayFont.Style))
                        using (var br = new SolidBrush(foreColor))
                        {
                            float y = area.Y;
                            while (s.Length > 0 && y + f.GetHeight(g) <= area.Bottom + 1)
                            {
                                int take = CountFit(g, s, f, area.Width);
                                if (take <= 0) take = 1;
                                g.DrawString(s.Substring(0, take), f, br, new PointF(area.X, y), SfNoWrap);
                                s = s.Substring(take);
                                y += f.GetHeight(g);
                            }
                        }
                    }
                    else
                    {
                        using (var br = new SolidBrush(Color.FromArgb(140, foreColor)))
                            g.DrawString("（文档为空）", displayFont, br, area, SfNoWrap);
                    }

                    IntPtr hbmp = bmp.GetHbitmap();
                    try
                    {
                        if (livePreview)
                        {
                            NativePoint pt = new NativePoint();
                            DwmSetIconicLivePreviewBitmap(Handle, hbmp, ref pt, 0);
                        }
                        else DwmSetIconicThumbnail(Handle, hbmp, 0);
                    }
                    finally { DeleteObject(hbmp); }
                }
            }
            catch { }
        }

        /// <summary>缩略图内折行：二分求出一行能放下的字符数</summary>
        private static int CountFit(Graphics g, string s, Font f, float width)
        {
            int lo = 1, hi = s.Length, best = 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (g.MeasureString(s.Substring(0, mid), f).Width <= width) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return best;
        }

        // ---------------- 键盘 / 滚轮 ----------------

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (logicalLines.Count == 0) return;
            switch (e.KeyCode)
            {
                case Keys.S:
                case Keys.D:
                case Keys.Down:
                case Keys.Right:
                    if (!e.Control && !e.Alt) MoveVisual(1);
                    break;
                case Keys.W:
                case Keys.A:
                case Keys.Up:
                case Keys.Left:
                    if (!e.Control && !e.Alt) MoveVisual(-1);
                    break;
                case Keys.Home: logIdx = 0; inner = 0; RecordProgress(); RefreshContent(); break;
                case Keys.End:
                    logIdx = logicalLines.Count - 1;
                    inner = GetWrapped(logIdx).Count - 1;
                    RecordProgress();
                    RefreshContent();
                    break;
                case Keys.PageDown: MoveVisual(5); break;
                case Keys.PageUp: MoveVisual(-5); break;
                case Keys.G: if (e.Control) GoToLine(); break;
                case Keys.O: if (e.Control) ChooseFile(); break;
                case Keys.Q: if (e.Control) Close(); break;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            MoveVisual(e.Delta > 0 ? -1 : 1);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            if (logicalLines.Count > 0) ChooseFile();
        }

        // ---------------- 右键菜单 ----------------

        private void BuildMenu()
        {
            menu = new ContextMenuStrip();
            menu.Opening += delegate
            {
                // 菜单展开状态用 menu.Visible 判断（Opening/Closed 在“从菜单里打开模态对话框”时
                // 可能不成对，以前用 modalDepth 计数会泄漏成永久 >0，导致之后永远不隐藏）
                var miTitle = (ToolStripMenuItem)menu.Items["miTitle"];
                miTitle.Text = titleBarHidden ? "显示标题栏" : "隐藏标题栏";
                miTitle.Enabled = !transparent; // 透明模式固定无边框
            menu.Items["miTopMost"].Text = topMostEnabled ? "取消窗口置顶" : "窗口置顶";
                var miAutoJump = (ToolStripMenuItem)menu.Items["miAutoJump"];
                miAutoJump.Checked = autoJumpOn;
                // 括号内显示已设置的跳转频率（“N秒跳一行”）
                miAutoJump.Text = autoJumpSeconds > 0 ? "自动跳转（" + autoJumpSeconds + "秒跳一行）" : "自动跳转";
                var miAutoHide = (ToolStripMenuItem)menu.Items["miAutoHide"];
                miAutoHide.Checked = autoHideOn;
                miAutoHide.Text = "失焦时自动隐藏";

                menu.Items["miAddShelf"].Enabled = !string.IsNullOrEmpty(currentFile);
            };

            menu.Items.Add(new ToolStripMenuItem("打开文件…", null, delegate { ChooseFile(); }));
            menu.Items.Add(new ToolStripMenuItem("添加到书架", null, delegate { AddCurrentToShelf(); }) { Name = "miAddShelf" });
            menu.Items.Add(new ToolStripMenuItem("书架…", null, delegate { ShowBookshelf(); }));
            menu.Items.Add(new ToolStripMenuItem("跳转到指定行…", null, delegate { GoToLine(); }));
            menu.Items.Add(new ToolStripMenuItem("设置…", null, delegate { ShowSettings(); }));

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("自动跳转", null, ToggleAutoJump) { Name = "miAutoJump", CheckOnClick = true });
            menu.Items.Add(new ToolStripMenuItem("隐藏标题栏", null, ToggleTitleBar) { Name = "miTitle" });
            menu.Items.Add(new ToolStripMenuItem("窗口置顶", null, ToggleTopMost) { Name = "miTopMost" });
            menu.Items.Add(new ToolStripMenuItem("失焦时自动隐藏", null, ToggleAutoHide) { Name = "miAutoHide", CheckOnClick = true });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("关于…", null, delegate { ShowAbout(); }));
            menu.Items.Add(new ToolStripMenuItem("退出", null, delegate { Close(); }));
            ContextMenuStrip = menu;
        }

        /// <summary>
        /// 自由拖动窗口时，如果回显区进入任务栏范围，临时置于任务栏上方；
        /// 拖出后恢复用户原来的 TopMost 设置，不需要额外的停靠模式。
        /// </summary>
        /// <summary>切换任务栏停靠。窗口停靠在任务栏区域，不修改任务栏本身。</summary>
        private void UpdateTaskbarAutoTopMost()
        {
            if (!IsHandleCreated || taskbarDocked) return;
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            RECT r;
            bool overTaskbar = taskbar != IntPtr.Zero && GetWindowRect(taskbar, out r)
                && Bounds.IntersectsWith(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
            if (overTaskbar)
            {
                if (!taskbarAutoTopMost && !topMostEnabled)
                {
                    taskbarAutoTopMost = true;
                    TopMost = true;
                }
            }
            else if (taskbarAutoTopMost)
            {
                taskbarAutoTopMost = false;
                TopMost = topMostEnabled;
            }
        }

        private void ToggleTaskbarDock(object sender, EventArgs e)
        {
            var mi = (ToolStripMenuItem)sender;
            if (mi.Checked)
            {
                dockRestoreBounds = Bounds;
                hasDockRestoreBounds = true;
                dockPreviousTitleBarHidden = titleBarHidden;
                dockPreviousTopMost = topMostEnabled;
                taskbarDocked = true;
                titleBarHidden = true;
                FormBorderStyle = FormBorderStyle.None;
                TopMost = true;
                taskbarDockTimer.Start();
                if (!ApplyTaskbarDockPosition())
                {
                    taskbarDocked = false;
                    titleBarHidden = dockPreviousTitleBarHidden;
                    FormBorderStyle = transparent || titleBarHidden ? FormBorderStyle.None : FormBorderStyle.Sizable;
                    topMostEnabled = dockPreviousTopMost;
                    TopMost = topMostEnabled;
                    taskbarDockTimer.Stop();
                    mi.Checked = false;
                    RunModal(delegate { return MessageBox.Show(this, "未找到 Windows 任务栏，无法停靠。", "任务栏停靠", MessageBoxButtons.OK, MessageBoxIcon.Warning); });
                    return;
                }
                SaveSettings();
            }
            else
            {
                taskbarDocked = false;
                taskbarDockTimer.Stop();
                titleBarHidden = transparent || dockPreviousTitleBarHidden;
                FormBorderStyle = titleBarHidden ? FormBorderStyle.None : FormBorderStyle.Sizable;
                topMostEnabled = dockPreviousTopMost;
                TopMost = topMostEnabled;
                if (hasDockRestoreBounds && dockRestoreBounds.Width > 0 && dockRestoreBounds.Height > 0)
                    Bounds = dockRestoreBounds;
                ReapplyHeight();
                RefreshContent();
                SaveSettings();
            }
        }

        /// <summary>把文字条放到当前 Windows 主任务栏中；任务栏移动后由定时器重新定位。</summary>
        private bool ApplyTaskbarDockPosition()
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            RECT r;
            if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out r)) return false;
            int tw = Math.Max(1, r.Right - r.Left);
            int th = Math.Max(1, r.Bottom - r.Top);
            int h = Math.Max(1, Height);
            int x, y, w;
            if (tw >= th)
            {
                // 横向任务栏：文字条位于任务栏中线，尽量不改变任务栏高度。
                w = tw;
                x = r.Left;
                y = r.Top + Math.Max(0, (th - h) / 2);
            }
            else
            {
                // 竖向任务栏空间通常很窄，放到任务栏右侧，避免把文字压成不可读的窄条。
                Screen taskbarScreen = Screen.FromHandle(taskbar);
                int available = taskbarScreen == null ? 720 : taskbarScreen.WorkingArea.Width - tw;
                w = Math.Max(220, Math.Min(720, available));
                x = r.Right;
                y = r.Top;
            }
            if (Bounds.X != x || Bounds.Y != y || Bounds.Width != w || Bounds.Height != h)
                SetBounds(x, y, w, h, BoundsSpecified.All);
            return true;
        }

        /// <summary>将当前文档加入书架；重复加入时仅更新该书的当前进度。</summary>
        private void AddCurrentToShelf()
        {
            if (string.IsNullOrEmpty(currentFile))
            {
                RunModal(delegate { return MessageBox.Show(this, "请先打开一本书。", "添加到书架", MessageBoxButtons.OK, MessageBoxIcon.Information); });
                return;
            }
            ShelfBook book = FindShelfBook(currentFile);
            if (book == null)
            {
                shelfBooks.Add(new ShelfBook(currentFile, logIdx, GetFileFingerprint(currentFile)));
                SaveSettings();
                RunModal(delegate { return MessageBox.Show(this, "已添加到书架。", "添加到书架", MessageBoxButtons.OK, MessageBoxIcon.Information); });
            }
            else
            {
                book.Line = logIdx;
                SaveSettings();
                RunModal(delegate { return MessageBox.Show(this, "这本书已在书架中，已更新阅读进度。", "添加到书架", MessageBoxButtons.OK, MessageBoxIcon.Information); });
            }
        }

        /// <summary>显示书架，并按所选书籍保存的逻辑行恢复阅读。</summary>
        private void ShowBookshelf()
        {
            if (shelfBooks.Count == 0)
            {
                RunModal(delegate { return MessageBox.Show(this, "书架还是空的。打开文档后，在右键菜单中选择“添加到书架”即可加入。", "书架", MessageBoxButtons.OK, MessageBoxIcon.Information); });
                return;
            }

            UpdateShelfProgress();
            using (var dlg = new BookshelfDialog(shelfBooks, currentFile))
            {
                if (RunModal(delegate { return dlg.ShowDialog(this); }) == DialogResult.OK && dlg.SelectedBook != null)
                {
                    ShelfBook selected = dlg.SelectedBook;
                    SaveSettings();
                    string path = ResolveBookPath(selected, true);
                    if (string.IsNullOrEmpty(path))
                    {
                        return;
                    }
                    SaveSettings();
                    LoadFile(path, false, selected.Line);
                }
                else SaveSettings(); // 也要保存书架中已移除的条目
            }
        }

        private ShelfBook FindShelfBook(string path)
        {
            foreach (ShelfBook book in shelfBooks)
                if (string.Equals(book.Path, path, StringComparison.OrdinalIgnoreCase)) return book;
            return null;
        }

        private void UpdateShelfProgress()
        {
            if (string.IsNullOrEmpty(currentFile)) return;
            ShelfBook book = FindShelfBook(currentFile);
            if (book != null) book.Line = Math.Max(0, logIdx);
        }

        /// <summary>在原磁盘中寻找移动后的同名同内容书籍，无法唯一确定时由用户手动定位。</summary>
        private string ResolveBookPath(ShelfBook book, bool allowManualSelection)
        {
            if (book == null) return "";
            if (File.Exists(book.Path))
            {
                if (string.IsNullOrEmpty(book.Fingerprint)) book.Fingerprint = GetFileFingerprint(book.Path);
                return book.Path;
            }

            string oldPath = book.Path;
            string found = FindMovedFile(oldPath, book.Fingerprint);
            if (!string.IsNullOrEmpty(found))
            {
                book.Path = found;
                if (string.IsNullOrEmpty(book.Fingerprint)) book.Fingerprint = GetFileFingerprint(found);
                if (string.Equals(lastFile, oldPath, StringComparison.OrdinalIgnoreCase)) lastFile = found;
                return found;
            }

            if (!allowManualSelection) return "";
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "重新定位书籍";
                ofd.Filter = "文本文档 (*.txt)|*.txt|Word 文档 (*.doc;*.docx)|*.doc;*.docx|所有文件 (*.*)|*.*";
                ofd.FileName = Path.GetFileName(book.Path);
                string directory = Path.GetDirectoryName(book.Path);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory)) ofd.InitialDirectory = directory;
                if (RunModal(delegate { return ofd.ShowDialog(this); }) != DialogResult.OK) return "";
                string previousPath = book.Path;
                book.Path = ofd.FileName;
                book.Fingerprint = GetFileFingerprint(book.Path);
                if (string.Equals(lastFile, previousPath, StringComparison.OrdinalIgnoreCase)) lastFile = book.Path;
                return book.Path;
            }
        }

        private string ResolveLastFilePath()
        {
            if (File.Exists(lastFile)) return lastFile;
            string oldPath = lastFile;
            ShelfBook book = FindShelfBook(lastFile);
            if (book != null)
            {
                string shelfPath = ResolveBookPath(book, true);
                if (!string.IsNullOrEmpty(shelfPath))
                {
                    lastFile = shelfPath;
                    if (string.IsNullOrEmpty(lastFileFingerprint)) lastFileFingerprint = book.Fingerprint;
                    return shelfPath;
                }
            }

            string found = FindMovedFile(oldPath, lastFileFingerprint);
            if (string.IsNullOrEmpty(found))
                found = FindMovedFileOnOtherDrives(oldPath, lastFileFingerprint);
            if (!string.IsNullOrEmpty(found))
            {
                lastFile = found;
                if (string.IsNullOrEmpty(lastFileFingerprint)) lastFileFingerprint = GetFileFingerprint(found);
                return found;
            }

            // 启动时原路径失效且无法自动确认时，让用户重新定位，而不是静默显示空窗口。
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "重新定位上次阅读的书籍";
                ofd.Filter = "文本文档 (*.txt)|*.txt|Word 文档 (*.doc;*.docx)|*.doc;*.docx|所有文件 (*.*)|*.*";
                try { ofd.FileName = Path.GetFileName(oldPath); } catch { }
                if (RunModal(delegate { return ofd.ShowDialog(this); }) == DialogResult.OK)
                {
                    lastFile = ofd.FileName;
                    lastFileFingerprint = GetFileFingerprint(lastFile);
                    return lastFile;
                }
            }
            return found;
        }

        private static string FindMovedFileOnOtherDrives(string oldPath, string fingerprint)
        {
            try
            {
                string oldRoot = Path.GetPathRoot(oldPath);
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady || string.Equals(drive.Name, oldRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    string found = FindMovedFile(Path.Combine(drive.RootDirectory.FullName, Path.GetFileName(oldPath)), fingerprint);
                    if (!string.IsNullOrEmpty(found)) return found;
                }
            }
            catch { }
            return "";
        }

        private static string FindMovedFile(string oldPath, string fingerprint)
        {
            if (string.IsNullOrEmpty(oldPath)) return "";
            string fileName;
            string root;
            try
            {
                fileName = Path.GetFileName(oldPath);
                root = Path.GetPathRoot(oldPath);
            }
            catch { return ""; }
            if (string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(root) || !Directory.Exists(root)) return "";

            string onlyMatch = "";
            var pending = new Queue<string>();
            Stopwatch timer = Stopwatch.StartNew();
            int scannedDirectories = 0;
            pending.Enqueue(root);
            while (pending.Count > 0 && scannedDirectories++ < 10000 && timer.ElapsedMilliseconds < 2500)
            {
                string directory = pending.Dequeue();
                try
                {
                    foreach (string candidate in Directory.GetFiles(directory, fileName))
                    {
                        if (!string.IsNullOrEmpty(fingerprint))
                        {
                            if (string.Equals(fingerprint, GetFileFingerprint(candidate), StringComparison.Ordinal)) return candidate;
                        }
                        else if (string.IsNullOrEmpty(onlyMatch)) onlyMatch = candidate;
                        else return ""; // 旧配置没有指纹时，多个同名文件不能安全判断
                    }
                    foreach (string child in Directory.GetDirectories(directory))
                    {
                        try
                        {
                            FileAttributes attributes = File.GetAttributes(child);
                            if ((attributes & FileAttributes.ReparsePoint) == 0) pending.Enqueue(child);
                        }
                        catch { }
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
            return onlyMatch;
        }

        private static string GetFileFingerprint(string path)
        {
            try
            {
                using (FileStream stream = File.OpenRead(path))
                using (SHA256 hash = SHA256.Create())
                    return Convert.ToBase64String(hash.ComputeHash(stream));
            }
            catch { return ""; }
        }

        /// <summary>隐藏/显示标题栏。隐藏后窗口变成一条无边框文字带，状态会记进配置，下次启动保持。</summary>
        private void ToggleTitleBar(object sender, EventArgs e)
        {
            if (transparent) return; // 透明模式固定无边框
            titleBarHidden = !titleBarHidden;
            FormBorderStyle = titleBarHidden ? FormBorderStyle.None : FormBorderStyle.Sizable;
            ReapplyHeight();
            RefreshContent();
            InvalidateThumbnail();
            SaveSettings();
        }

        /// <summary>窗口置顶：即使点击其他应用，本窗口也始终显示在最上层不被覆盖</summary>
        private void ToggleTopMost(object sender, EventArgs e)
        {
            topMostEnabled = !topMostEnabled;
            if (!taskbarAutoTopMost) TopMost = topMostEnabled;
            SaveSettings();
        }

        /// <summary>模态对话框打开期间暂停自动隐藏（防止设置/选文件时主窗口消失）</summary>
        private DialogResult RunModal(Func<DialogResult> show)
        {
            modalDepth++;
            try { return show(); }
            finally { modalDepth--; }
        }

        /// <summary>
        /// 是否有菜单/对话框正挡在前面。菜单直接用 Visible 判断，
        /// 不再用 Opening/Closed 计数（从菜单项里弹模态对话框时 Closed 可能丢失，
        /// 计数会永久大于 0，导致之后点哪里都不会隐藏）。
        /// </summary>
        private bool IsModalUIOpen()
        {
            if (modalDepth > 0) return true;
            if (menu != null && menu.Visible) return true;
            if (trayMenu != null && trayMenu.Visible) return true;
            return false;
        }

        /// <summary>关于对话框：显示当前版本号（程序集版本）与构建更新时间</summary>
        private void ShowAbout()
        {
            DateTime bt = GetBuildTime();
            string text = "一线潜伏 StealthLine\n版本号：" + typeof(Program).Assembly.GetName().Version
                + "\n更新时间：" + (bt == DateTime.MinValue ? "未知" : bt.ToString("yyyy-MM-dd HH:mm"));
            RunModal(delegate
            {
                return MessageBox.Show(this, text, "关于", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        /// <summary>读取自身 exe 的 PE 链接时间戳作为构建时间（不依赖文件复制时间）</summary>
        private static DateTime GetBuildTime()
        {
            try
            {
                byte[] data = File.ReadAllBytes(Application.ExecutablePath);
                int pe = BitConverter.ToInt32(data, 0x3C);     // PE 头偏移
                uint ts = BitConverter.ToUInt32(data, pe + 8); // TimeDateStamp（UTC 秒数）
                return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(ts).ToLocalTime();
            }
            catch { return DateTime.MinValue; }
        }

        /// <summary>
        /// 失焦即隐藏的开关：勾选后只要点击软件以外的区域，窗口立即隐藏，
        /// 只留下托盘图标（右下角 ^ 里），单击图标即可继续阅读。
        /// 取消勾选则恢复“窗口一直显示”。
        /// </summary>
        private void ToggleAutoHide(object sender, EventArgs e)
        {
            var mi = (ToolStripMenuItem)sender;
            if (mi.Checked)
            {
                autoHideOn = true;
                mi.Text = "失焦时自动隐藏";
                // 只按“失焦”（点击软件以外的区域）隐藏：鼠标移开文字条不会隐藏，
                // 因此这里不需要定时器兜底，避免任何“鼠标离开多久后隐藏”的行为。
                SaveSettings();
                EnsureTrayIcon(); // 开启时立即确保托盘图标已注册并复查，隐藏后可在任务栏 ^ 隐藏托盘找到
                LogLine("开启失焦隐藏: trayIconAdded=" + trayIconAdded + " hotkey=" + globalRevealHotKeyRegistered
                    + " 完整性=" + IntegrityLevelName());
                if (!trayIconAdded)
                    RunModal(delegate
                    {
                        string msg = IsBelowMediumIntegrity()
                            ? "当前程序运行在低完整性级别（由沙盒启动，或所在目录带有低完整性安全标签），Windows 安全机制阻止了托盘图标注册。\n"
                              + "请把 StealthLine.exe 复制到桌面等普通目录后双击启动，隐藏后即可在任务栏 ^ 隐藏托盘内看到图标。\n\n"
                              + "本次隐藏后仍可按 Ctrl+Alt+R 唤回窗口。"
                            : "托盘图标没能注册到通知区域（详见程序目录下的 StealthLine.log）。\n窗口隐藏后仍可按 Ctrl+Alt+R 唤回。";
                        return MessageBox.Show(this, msg, "失焦时隐藏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
            }
            else
            {
                autoHideOn = false;
                if (hiddenByAuto) RevealFromAutoHide(); // 关闭开关时恢复显示
                SaveSettings();
            }
        }

        /// <summary>从自动隐藏状态恢复窗口，并强制刷新普通/透明模式的文字内容。</summary>
        private void RevealFromAutoHide()
        {
            if (isClosing || IsDisposed || Disposing) return;
            hiddenByAuto = false;
            if (autoHideRevealBounds.Width > 0 && autoHideRevealBounds.Height > 0)
                Bounds = autoHideRevealBounds;
            Show();
            Visible = true;
            if (IsHandleCreated) ShowWindow(Handle, SW_SHOWNOACTIVATE);
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            BringToFront();
            autoHideSuppressUntil = DateTime.UtcNow.AddMilliseconds(600);
            if (IsHandleCreated) SetForegroundWindow(Handle);
            Activate();
            LogLine("唤回窗口: bounds=" + Bounds);
            RefreshContent();
            Invalidate();
            Update();
        }

        /// <summary>Ctrl+Alt+R 全局唤回：即使窗口已隐藏且当前焦点在其他程序，也能显示回显区。</summary>
        private void RevealFromGlobalHotKey()
        {
            if (isClosing || IsDisposed || Disposing) return;
            if (hiddenByAuto)
            {
                RevealFromAutoHide();
                return;
            }
            if (!Visible)
            {
                if (autoHideRevealBounds.Width > 0 && autoHideRevealBounds.Height > 0)
                    Bounds = autoHideRevealBounds;
                Show();
                Visible = true;
                if (IsHandleCreated) ShowWindow(Handle, SW_SHOWNOACTIVATE);
            }
            RefreshContent();
            Invalidate();
            Update();
        }

        // ---------------- 托盘图标 ----------------

        /// <summary>托盘图标：任务栏不显示本软件，改在系统托盘驻留；左键唤回窗口，右键菜单提供"显示/退出"。</summary>
        private void InitTrayIcon()
        {
            // 托盘图标使用 exe 内嵌的程序图标；提取失败时退化为系统图标
            try { trayIconImage = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { trayIconImage = null; }
            if (trayIconImage == null) trayIconImage = SystemIcons.Application;

            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add(new ToolStripMenuItem("显示", null, delegate { RevealFromTray(); }));
            trayMenu.Items.Add(new ToolStripMenuItem("打开配置文件位置", null, delegate { OpenConfigFolder(); }));
            trayMenu.Items.Add(new ToolStripMenuItem("退出", null, delegate { Close(); }));

            // explorer 重启后会广播 TaskbarCreated，届时需要把图标重新加回去
            taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");
            LogLine("启动: exe=" + Application.ExecutablePath + " 配置=" + ReadConfigPath()
                + " 完整性=" + IntegrityLevelName());
        }

        /// <summary>处理托盘图标的鼠标回调（版本 4 的 lParam 低 16 位是鼠标消息）。</summary>
        private void HandleTrayMessage(IntPtr lParam)
        {
            int message = (int)(lParam.ToInt64() & 0xFFFF);
            if (message == WM_LBUTTONUP || message == WM_LBUTTONDBLCLK) RevealFromTray();
            else if (message == NIN_SELECT) RevealFromTray();
            else if (message == NIN_KEYSELECT)
            {
                // 空格键弹出菜单，回车直接唤回窗口
                if (GetKeyState(VK_SPACE) < 0) ShowTrayMenu(true);
                else RevealFromTray();
            }
            else if (message == WM_RBUTTONUP) ShowTrayMenu(false);
            else if (message == WM_CONTEXTMENU) ShowTrayMenu(true);
        }

        /// <summary>弹出托盘右键菜单（不依赖 NotifyIcon 组件）。</summary>
        private void ShowTrayMenu(bool fromKeyboard)
        {
            if (trayMenu == null || trayMenu.Visible) return;
            // 先让窗口取得前台权限再弹出菜单：否则主窗口隐藏时菜单可能无法自动失焦关闭，
            // 卡在 trayMenu.Visible=true 会让 IsModalUIOpen() 一直为真，导致后续失焦隐藏失效。
            if (IsHandleCreated) SetForegroundWindow(Handle);
            TrayNotifyRect tr;
            if (fromKeyboard && TryGetTrayRect(out tr))
                trayMenu.Show(new Point(tr.Left, tr.Top), ToolStripDropDownDirection.AboveLeft);
            else
                trayMenu.Show(Cursor.Position);
            if (IsHandleCreated) PostMessage(Handle, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>打开配置所在文件夹（定位到当前实际使用的配置文件）</summary>
        private void OpenConfigFolder()
        {
            try
            {
                string path = ReadConfigPath();
                if (!File.Exists(path)) path = PrimaryConfigPath;
                if (!File.Exists(path)) path = Path.GetDirectoryName(path);
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch { }
        }
        /// <summary>托盘唤回：恢复窗口并激活，使用户能立即翻行/拖动。</summary>
        private void RevealFromTray()
        {
            if (isClosing || IsDisposed || Disposing) return;
            if (hiddenByAuto || !Visible) RevealFromAutoHide(); // 隐藏状态下直接走“显示”路径
            else RevealFromGlobalHotKey();
            Activate();
        }

        /// <summary>
        /// 失焦隐藏：只有在右键菜单里勾选了“失焦时隐藏”时才生效；
        /// 点击软件以外的区域会立即隐藏（任务栏与 Alt+Tab 中也消失），只留托盘图标，
        /// 单击托盘图标（或右键菜单“显示”、Ctrl+Alt+R）即可恢复阅读；
        /// 菜单/对话框打开期间（modalDepth>0）不触发，避免设置或选文件时主窗口消失。
        /// 未开启该选项时窗口保持显示——否则点一下别的窗口软件就不见了，看着像“退出”。
        /// </summary>
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (isClosing || IsDisposed || Disposing) return; // 关闭过程中失焦不再触发隐藏，避免干扰 Close()
            if (!autoHideOn) return;
            if (DateTime.UtcNow < autoHideSuppressUntil) return;
            if (IsModalUIOpen() || !Visible || hiddenByAuto)
            {
                LogLine("失焦但未隐藏: modal=" + IsModalUIOpen() + " visible=" + Visible + " hiddenByAuto=" + hiddenByAuto);
                return;
            }
            if (WindowState == FormWindowState.Minimized || !IsHandleCreated) return;
            hiddenByAuto = true; // 复用自动隐藏的恢复逻辑（Ctrl+Alt+R、托盘、悬停回显）
            autoHideRevealBounds = Bounds;
            EnsureTrayIcon(); // 进入隐藏前确保托盘图标已注册，隐藏后可在任务栏 ^ 隐藏托盘找到
            Hide();
            LogLine("失焦隐藏窗口: bounds=" + Bounds + " trayIconAdded=" + trayIconAdded);
        }

        /// <summary>自动跳转开关：开启时先弹出“N秒跳一行”频率设置，确定后按该频率定时向下翻行</summary>
        private void ToggleAutoJump(object sender, EventArgs e)
        {
            var mi = (ToolStripMenuItem)sender;
            if (mi.Checked)
            {
                // 开启：弹出频率设置，确认后才真正生效（取消则不开启）
                using (var dlg = new AutoJumpDialog(autoJumpSeconds))
                {
                    if (RunModal(delegate { return dlg.ShowDialog(this); }) == DialogResult.OK)
                    {
                        autoJumpSeconds = dlg.Seconds;
                        autoJumpTimer.Interval = autoJumpSeconds * 1000;
                        autoJumpTimer.Start();
                        autoJumpOn = true;
                        SaveSettings();
                    }
                    else mi.Checked = false;
                }
            }
            else
            {
                autoJumpTimer.Stop();
                autoJumpOn = false;
                SaveSettings();
            }
        }

        // ---------------- 跳转到指定行 ----------------

        private void GoToLine()
        {
            if (logicalLines.Count == 0) return;
            using (var dlg = new GoToLineDialog(logIdx + 1, logicalLines.Count))
            {
                if (RunModal(delegate { return dlg.ShowDialog(this); }) == DialogResult.OK)
                {
                    logIdx = dlg.TargetLine;
                    inner = 0;
                    RecordProgress();
                    RefreshContent();
                }
            }
        }

        // ---------------- 文件读取 ----------------

        private void ChooseFile()
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "选择文档";
                ofd.Filter = "支持的文档 (*.doc;*.docx;*.txt)|*.doc;*.docx;*.txt|所有文件 (*.*)|*.*";
                ofd.CheckFileExists = true;
                if (RunModal(delegate { return ofd.ShowDialog(this); }) == DialogResult.OK)
                    LoadFile(ofd.FileName, false, -1);
            }
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0) LoadFile(files[0], false, -1);
        }

        /// <summary>读入文档；silent=true 时（启动自动恢复）失败不弹窗</summary>
        /// <param name="resumeLine">要恢复的 0-based 逻辑行；-1 表示从开头打开。</param>
        private void LoadFile(string path, bool silent, int resumeLine)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                List<string> lines = ReadDocument(path);
                logicalLines = lines;
                currentFile = path;
                // 任务栏标题保持伪装（不显示"文件名-StealthLine"）
                btnOpen.Visible = false;
                ActiveControl = null;
                InitWrapCache();   // 只建缓存骨架，不折行——大文档打开瞬间完成
                lastLayoutWidth = -1;
                logIdx = resumeLine < 0 ? 0 : Math.Min(resumeLine, Math.Max(0, logicalLines.Count - 1));
                inner = 0;
                lastFile = path;   // 记忆该文档为“上次阅读”
                lastFileFingerprint = GetFileFingerprint(path);
                lastLine = logIdx;
                UpdateShelfProgress();
                saveTimer.Stop();
                int nc = Height - ClientSize.Height;
                if (Height != DesiredClientHeight() + nc) Height = DesiredClientHeight() + nc; // 读入后变回单行高度
                InvalidateThumbnail();
                RefreshContent();
            }
            catch (Exception ex)
            {
                if (!silent)
                    RunModal(delegate { return MessageBox.Show(this, "读取失败：\n" + ex.Message, "一线潜伏", MessageBoxButtons.OK, MessageBoxIcon.Error); });
            }
            finally { Cursor = Cursors.Default; }
        }

        /// <summary>启动时自动恢复上次阅读的文档与位置</summary>
        private void RestoreProgress()
        {
            string path = ResolveLastFilePath();
            if (string.IsNullOrEmpty(path)) return;
            int target = lastLine; // 先取保存的行号（LoadFile 会把 lastLine 重置为 0）
            try
            {
                SaveSettings(); // 路径迁移后立即落盘，避免启动期间异常退出再次丢失新位置（启动阶段不打扰用户）
                LoadFile(path, true, target);
            }
            catch { /* 恢复失败则静默回到初始界面 */ }
        }

        private static List<string> ReadDocument(string path)
        {
            string ext = Path.GetExtension(path);
            if (!string.IsNullOrEmpty(ext)) ext = ext.ToLowerInvariant();
            if (ext == ".docx") return ReadDocx(path);
            if (ext == ".doc") return ReadDoc(path);
            return ReadTxt(path);
        }

        private static List<string> ReadTxt(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            Encoding enc = DetectEncoding(data);
            string text = enc.GetString(data);
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1); // 去掉 BOM
            return SplitLines(text);
        }

        private static Encoding DetectEncoding(byte[] data)
        {
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) return Encoding.UTF8;
            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) return Encoding.Unicode;
            if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) return Encoding.BigEndianUnicode;
            try { new UTF8Encoding(false, true).GetString(data); return Encoding.UTF8; }
            catch { }
            try { return Encoding.GetEncoding("GB18030"); }
            catch { }
            try { return Encoding.GetEncoding(936); }
            catch { }
            return Encoding.Default;
        }

        private static List<string> SplitLines(string text)
        {
            var result = new List<string>();
            string[] raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < raw.Length; i++)
            {
                string s = raw[i].TrimEnd();
                if (s.Length == 0 && (i == 0 || i == raw.Length - 1)) continue;
                result.Add(s);
            }
            while (result.Count > 0 && result[result.Count - 1].Trim().Length == 0)
                result.RemoveAt(result.Count - 1);
            return result;
        }

        private static List<string> ReadDocx(string path)
        {
            var result = new List<string>();
            using (ZipArchive zip = ZipFile.OpenRead(path))
            {
                ZipArchiveEntry entry = zip.GetEntry("word/document.xml");
                if (entry == null) entry = zip.GetEntry(@"word\document.xml"); // 兼容个别工具用反斜杠分隔
                if (entry == null) throw new Exception("不是有效的 .docx 文件（缺少 word/document.xml）");
                XDocument doc;
                using (Stream s = entry.Open())
                using (var sr = new StreamReader(s, Encoding.UTF8))
                    doc = XDocument.Load(sr);
                foreach (XElement p in doc.Descendants().Where(x => x.Name.LocalName == "p"))
                {
                    var sb = new StringBuilder();
                    foreach (XNode node in p.DescendantNodes())
                    {
                        XText t = node as XText;
                        if (t != null)
                        {
                            XElement parent = t.Parent;
                            if (parent != null && parent.Name.LocalName == "t")
                                sb.Append(t.Value);
                            continue;
                        }
                        XElement el = node as XElement;
                        if (el != null)
                        {
                            if (el.Name.LocalName == "br") sb.Append('\n');
                            else if (el.Name.LocalName == "tab") sb.Append('\t');
                        }
                    }
                    foreach (string seg in sb.ToString().Split('\n'))
                        result.Add(seg);
                }
            }
            while (result.Count > 0 && result[result.Count - 1].Trim().Length == 0)
                result.RemoveAt(result.Count - 1);
            return result;
        }

        private static List<string> ReadDoc(string path)
        {
            List<string> viaWord = TryReadWithWord(path);
            if (viaWord != null) return viaWord;
            List<string> heuristic = TryDocHeuristic(File.ReadAllBytes(path));
            if (heuristic.Count > 0) return heuristic;
            throw new Exception("无法解析该 .doc 文件：未检测到 Word 组件，且无法自动提取文本。\n建议将文档另存为 .docx 或 .txt 后再打开。");
        }

        /// <summary>优先用本机 Word(COM) 读取旧版 .doc；未安装 Word 则返回 null</summary>
        private static List<string> TryReadWithWord(string path)
        {
            try
            {
                Type wordType = Type.GetTypeFromProgID("Word.Application");
                if (wordType == null) return null;
                dynamic app = Activator.CreateInstance(wordType);
                try
                {
                    app.Visible = false;
                    app.DisplayAlerts = 0;
                    dynamic doc = app.Documents.Open(path, false, true, false);
                    try
                    {
                        return SplitLines((string)doc.Content.Text);
                    }
                    finally { doc.Close(0); }
                }
                finally { app.Quit(); }
            }
            catch { return null; }
        }

        private static Encoding GetGbk()
        {
            try { return Encoding.GetEncoding("GB18030"); }
            catch { return Encoding.GetEncoding(936); }
        }

        /// <summary>启发式提取 .doc 二进制中的文本（无 Word 时的兜底方案）</summary>
        private static List<string> TryDocHeuristic(byte[] data)
        {
            Encoding gbk = GetGbk();
            List<string> r8 = ExtractGbkRuns(data, gbk);
            List<string> r16 = ExtractUtf16Runs(data);
            int n8 = 0, n16 = 0;
            foreach (string s in r8) n8 += s.Length;
            foreach (string s in r16) n16 += s.Length;
            return n16 > n8 ? r16 : r8;
        }

        private static bool IsTextByte(byte b)
        {
            if (b >= 0x20 && b <= 0x7E) return true;
            if (b >= 0x81 && b <= 0xFE) return true;
            return false;
        }

        private static List<string> ExtractGbkRuns(byte[] data, Encoding gbk)
        {
            var blocks = new List<StringBuilder>();
            var cur = new StringBuilder();
            var run = new List<byte>();
            int bad = 0;
            Action flushRun = delegate
            {
                if (run.Count >= 3)
                {
                    string s = gbk.GetString(run.ToArray());
                    if (s.IndexOf('�') < 0)
                    {
                        if (cur.Length > 0 && cur[cur.Length - 1] != '\n') cur.Append('\n');
                        cur.Append(s);
                    }
                }
                run.Clear();
            };
            int i = 0;
            while (i < data.Length)
            {
                byte b = data[i];
                if (b == 0x0D || b == 0x0A)
                {
                    flushRun();
                    if (cur.Length > 0 && cur[cur.Length - 1] != '\n') cur.Append('\n');
                    i++; bad = 0;
                }
                else if (IsTextByte(b)) { run.Add(b); bad = 0; i++; }
                else
                {
                    flushRun();
                    bad++;
                    i++;
                    if (bad >= 3) { if (cur.Length > 0) blocks.Add(cur); cur = new StringBuilder(); }
                }
            }
            flushRun();
            if (cur.Length > 0) blocks.Add(cur);
            return BestBlock(blocks);
        }

        private static List<string> ExtractUtf16Runs(byte[] data)
        {
            List<string> best = null;
            foreach (int off in new[] { 0, 1 })
            {
                var cur = new StringBuilder();
                var blocks = new List<StringBuilder>();
                int bad = 0;
                for (int k = off; k + 1 < data.Length; k += 2)
                {
                    ushort v = (ushort)(data[k] | (data[k + 1] << 8));
                    bool ok;
                    if (v == 0x0D || v == 0x0A || v == 0x09) ok = true;
                    else if (v >= 0x20 && v <= 0x7E) ok = true;
                    else if (v >= 0x4E00 && v <= 0x9FFF) ok = true;
                    else ok = false;
                    if (ok)
                    {
                        cur.Append((v == 0x0D || v == 0x0A) ? '\n' : (char)v);
                        bad = 0;
                    }
                    else
                    {
                        bad++;
                        if (bad >= 2) { if (cur.Length > 0) blocks.Add(cur); cur = new StringBuilder(); }
                    }
                }
                if (cur.Length > 0) blocks.Add(cur);
                List<string> r = BestBlock(blocks);
                if (best == null || r.Count > best.Count) best = r;
            }
            return best ?? new List<string>();
        }

        private static bool LooksLikeText(string s)
        {
            if (s.IndexOf('�') >= 0) return false;
            int cjk = 0, letters = 0;
            foreach (char c in s)
            {
                if (c >= 0x4E00 && c <= 0x9FFF) cjk++;
                else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) letters++;
            }
            return cjk >= 3 || letters >= 6;
        }

        private static List<string> BestBlock(List<StringBuilder> blocks)
        {
            StringBuilder best = null;
            int bestLen = -1;
            foreach (StringBuilder bl in blocks)
            {
                if (bl.Length > bestLen) { bestLen = bl.Length; best = bl; }
            }
            var result = new List<string>();
            if (best == null || bestLen < 20) return result;
            foreach (string raw in best.ToString().Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length >= 2 && LooksLikeText(line) && !result.Contains(line))
                    result.Add(line);
            }
            return result;
        }

        // ---------------- 设置与持久化 ----------------

        private void ShowSettings()
        {
            using (var dlg = new SettingsDialog(displayFont, backColor, foreColor, transparent))
            {
                if (RunModal(delegate { return dlg.ShowDialog(this); }) == DialogResult.OK)
                {
                    Font old = displayFont;
                    displayFont = dlg.SelectedFont;
                    backColor = dlg.BackgroundColor;
                    foreColor = dlg.TextColor;
                    bool wasTransparent = transparent;
                    transparent = dlg.Transparent;
                    BackColor = transparent ? TRANSPARENT_KEY : backColor;
                    if (transparent)
                    {
                        // 透明模式：固定无边框，隐藏子控件（分层窗口不渲染子控件）
                        titleBarHidden = true;
                        FormBorderStyle = FormBorderStyle.None;
                        btnOpen.Visible = false;
                    }
                    else
                    {
                        // 已读入文档时按钮保持隐藏——否则按钮会重新出现并挡住文档，
                        // 界面看起来像"需要重新加载文档"
                        btnOpen.Visible = currentFile == null;
                        FormBorderStyle = titleBarHidden ? FormBorderStyle.None : FormBorderStyle.Sizable;
                    }
                    if (transparent != wasTransparent) RecreateHandle(); // 切换分层窗口样式
                    if (old != null && old != dlg.SelectedFont) old.Dispose();
                    InvalidateWraps(); // 字号变化 → 折行失效，按需重折
                    ClampInner();
                    ReapplyHeight();
                    RefreshContent();
                    string saveError = SaveSettings();
                    if (saveError.Length > 0)
                        RunModal(delegate
                        {
                            return MessageBox.Show(this, "设置已生效，但无法保存到配置文件，重启后会恢复成原样。\n原因：" + saveError,
                                "设置未保存", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        });
                }
            }
        }

        /// <summary>保存配置；返回空串表示成功，否则返回最后一次写入失败的原因。</summary>
        private string SaveSettings()
        {
            try
            {
                UpdateShelfProgress();
                var sb = new StringBuilder();
                sb.AppendLine("FontName=" + displayFont.FontFamily.Name);
                sb.AppendLine("FontSize=" + displayFont.SizeInPoints);
                sb.AppendLine("BackColor=" + backColor.ToArgb());
                sb.AppendLine("ForeColor=" + foreColor.ToArgb());
                sb.AppendLine("Transparent=" + (transparent ? 1 : 0));
                sb.AppendLine("TitleBarHidden=" + (titleBarHidden ? 1 : 0));
                sb.AppendLine("TopMost=" + (topMostEnabled ? 1 : 0));
                sb.AppendLine("AutoHide=" + (autoHideOn ? 1 : 0));
                sb.AppendLine("AutoHideSeconds=" + autoHideSeconds);
                sb.AppendLine("AutoJump=" + (autoJumpOn ? 1 : 0));
                sb.AppendLine("AutoJumpSeconds=" + autoJumpSeconds);
                sb.AppendLine("TaskbarDock=" + (taskbarDocked ? 1 : 0));
                sb.AppendLine("DockPreviousTitle=" + (dockPreviousTitleBarHidden ? 1 : 0));
                sb.AppendLine("DockPreviousTopMost=" + (dockPreviousTopMost ? 1 : 0));
                if (hasDockRestoreBounds)
                {
                    sb.AppendLine("DockRestoreX=" + dockRestoreBounds.X);
                    sb.AppendLine("DockRestoreY=" + dockRestoreBounds.Y);
                    sb.AppendLine("DockRestoreW=" + dockRestoreBounds.Width);
                    sb.AppendLine("DockRestoreH=" + dockRestoreBounds.Height);
                }
                // 阅读进度：始终写“上次阅读”的文档与行号（未打开文档时保持历史值）
                sb.AppendLine("LastFile=" + lastFile);
                sb.AppendLine("LastLine=" + lastLine);
                if (!string.IsNullOrEmpty(lastFileFingerprint))
                    sb.AppendLine("LastFileFingerprint=" + lastFileFingerprint);
                // 路径采用 Base64 编码，避免路径中的等号或特殊字符破坏 ini 格式。
                foreach (ShelfBook book in shelfBooks)
                {
                    if (!string.IsNullOrEmpty(book.Path))
                        sb.AppendLine("ShelfBook=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(book.Path)) + "|" + Math.Max(0, book.Line) + "|" + book.Fingerprint);
                }
                // 窗口位置：最小化时取还原后的位置，避免存下 -32000 之类的最小化坐标
                Point pos = WindowState == FormWindowState.Normal ? Location : RestoreBounds.Location;
                sb.AppendLine("PosX=" + pos.X);
                sb.AppendLine("PosY=" + pos.Y);
                return SaveConfigFile(sb.ToString());
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>
        /// 首次以 StealthLine 启动时，如果新配置尚不存在，自动从旧版 LineReader 的配置复制一份过来，
        /// 保住阅读进度、书架与偏好设置（旧文件原样保留作备份，不删除）。
        /// </summary>
        private static void MigrateLegacyConfig()
        {
            try
            {
                if (File.Exists(PrimaryConfigPath) || File.Exists(PortableConfigPath)) return;
                string legacyPrimary = LegacyPrimaryConfigPath;
                string legacyPortable = LegacyPortableConfigPath;
                bool hasPrimary = File.Exists(legacyPrimary);
                bool hasPortable = File.Exists(legacyPortable);
                string legacyPath = "";
                if (hasPrimary && hasPortable)
                {
                    DateTime p1 = new FileInfo(legacyPrimary).LastWriteTimeUtc;
                    DateTime p2 = new FileInfo(legacyPortable).LastWriteTimeUtc;
                    legacyPath = p2 > p1 ? legacyPortable : legacyPrimary;
                }
                else if (hasPrimary) legacyPath = legacyPrimary;
                else if (hasPortable) legacyPath = legacyPortable;

                if (legacyPath.Length == 0) return;
                string content = File.ReadAllText(legacyPath, Encoding.UTF8);
                string error = SaveConfigFile(content);
                LogLine("旧版配置迁移: from=" + legacyPath + " to=" + ReadConfigPath()
                    + (error.Length == 0 ? "" : " error=" + error));
            }
            catch (Exception ex)
            {
                LogLine("旧版配置迁移异常: " + ex.Message);
            }
        }

        private void LoadSettings()
        {
            MigrateLegacyConfig();
            displayFont = new Font("微软雅黑", 14f);
            backColor = Color.FromArgb(16, 16, 20);
            foreColor = Color.FromArgb(222, 222, 222);
            transparent = false;
            topMostEnabled = false;
            lastFile = "";
            lastLine = 0;
            lastFileFingerprint = "";
            shelfBooks = new List<ShelfBook>();
            autoJumpOn = false; // 自动跳转默认关闭
            autoJumpSeconds = 0;
            autoHideOn = false; // 失焦自动隐藏默认关闭
            autoHideSeconds = 0;
            taskbarDocked = false;
            hasDockRestoreBounds = false;
            dockPreviousTitleBarHidden = false;
            dockPreviousTopMost = false;
            hasSavedPos = false; // 首次启动居中显示
            try
            {
                string readPath = ReadConfigPath();
                if (File.Exists(readPath))
                {
                    foreach (string raw in File.ReadAllLines(readPath, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Trim();
                        if (k == "FontName")
                        {
                            float size = displayFont.SizeInPoints;
                            try { displayFont = new Font(v, size); } catch { }
                        }
                        else if (k == "FontSize")
                        {
                            float s;
                            // 下限与设置面板一致，防止历史配置把窗口压成细缝
                            if (float.TryParse(v, out s) && s >= MIN_FONT_SIZE && s <= MAX_FONT_SIZE)
                                displayFont = new Font(displayFont.FontFamily, s);
                        }
                        else if (k == "BackColor") { int a; if (int.TryParse(v, out a)) backColor = Color.FromArgb(a); }
                        else if (k == "ForeColor") { int a; if (int.TryParse(v, out a)) foreColor = Color.FromArgb(a); }
                        else if (k == "Transparent") { int t; if (int.TryParse(v, out t)) transparent = t != 0; }
                        else if (k == "TitleBarHidden") { int t; if (int.TryParse(v, out t)) titleBarHidden = t != 0; }
                        else if (k == "TopMost") { int t; if (int.TryParse(v, out t)) topMostEnabled = t != 0; }
                        else if (k == "AutoHide") { int t; if (int.TryParse(v, out t)) autoHideOn = t != 0; }
                        else if (k == "AutoHideSeconds") { int n; if (int.TryParse(v, out n) && n >= 1) autoHideSeconds = n; }
                        else if (k == "AutoJump") { int t; if (int.TryParse(v, out t)) autoJumpOn = t != 0; }
                        else if (k == "AutoJumpSeconds") { int n; if (int.TryParse(v, out n) && n >= 1) autoJumpSeconds = n; }
                        // 旧版本的“任务栏停靠”配置不再启用专门模式；现在直接自由拖动即可。
                        else if (k == "TaskbarDock") { taskbarDocked = false; }
                        else if (k == "DockPreviousTitle") { int t; if (int.TryParse(v, out t)) dockPreviousTitleBarHidden = t != 0; }
                        else if (k == "DockPreviousTopMost") { int t; if (int.TryParse(v, out t)) dockPreviousTopMost = t != 0; }
                        else if (k == "DockRestoreX") { int n; if (int.TryParse(v, out n)) { dockRestoreBounds.X = n; hasDockRestoreBounds = true; } }
                        else if (k == "DockRestoreY") { int n; if (int.TryParse(v, out n)) { dockRestoreBounds.Y = n; hasDockRestoreBounds = true; } }
                        else if (k == "DockRestoreW") { int n; if (int.TryParse(v, out n) && n > 0) { dockRestoreBounds.Width = n; hasDockRestoreBounds = true; } }
                        else if (k == "DockRestoreH") { int n; if (int.TryParse(v, out n) && n > 0) { dockRestoreBounds.Height = n; hasDockRestoreBounds = true; } }
                        else if (k == "LastFile") { if (v.Length > 0) lastFile = v; }
                        else if (k == "LastLine") { int n; if (int.TryParse(v, out n)) lastLine = n; }
                        else if (k == "LastFileFingerprint") { lastFileFingerprint = v; }
                        else if (k == "ShelfBook")
                        {
                            ShelfBook book = ParseShelfBook(v);
                            if (book != null && FindShelfBook(book.Path) == null) shelfBooks.Add(book);
                        }
                        else if (k == "PosX") { int n; if (int.TryParse(v, out n)) { savedPosX = n; hasSavedPos = true; } }
                        else if (k == "PosY") { int n; if (int.TryParse(v, out n)) { savedPosY = n; hasSavedPos = true; } }
                    }
                }
            }
            catch { }
            TopMost = topMostEnabled;
        }

        private static ShelfBook ParseShelfBook(string value)
        {
            try
            {
                string[] parts = value.Split('|');
                if (parts.Length < 2) return null;
                int line;
                if (!int.TryParse(parts[1], out line)) return null;
                string path = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
                if (string.IsNullOrEmpty(path)) return null;
                return new ShelfBook(path, Math.Max(0, line), parts.Length >= 3 ? parts[2] : "");
            }
            catch { return null; }
        }
    }

    /// <summary>书架中的一项：文件路径与该文件最后阅读到的逻辑行。</summary>
    class ShelfBook
    {
        public string Path;
        public int Line;
        public string Fingerprint;

        public ShelfBook(string path, int line, string fingerprint)
        {
            Path = path;
            Line = Math.Max(0, line);
            Fingerprint = fingerprint ?? "";
        }

        public override string ToString()
        {
            string name;
            try { name = System.IO.Path.GetFileName(Path); }
            catch { name = Path; }
            if (string.IsNullOrEmpty(name)) name = Path;
            return name + "  （第 " + (Line + 1) + " 行）";
        }
    }

    /// <summary>书架窗口：选择书籍后返回给主窗口打开，也可移除不再需要的条目。</summary>
    class BookshelfDialog : Form
    {
        private readonly List<ShelfBook> books;
        private readonly ListBox list;
        private readonly Label details;
        public ShelfBook SelectedBook { get; private set; }

        public BookshelfDialog(List<ShelfBook> books, string currentFile)
        {
            this.books = books;
            Text = "书架";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(530, 330);
            Font = new Font("微软雅黑", 9f);

            var hint = new Label();
            hint.Text = "双击书籍即可从上次阅读位置继续：";
            hint.SetBounds(16, 14, 400, 20);
            Controls.Add(hint);

            list = new ListBox();
            list.SetBounds(16, 40, 498, 190);
            list.HorizontalScrollbar = true;
            list.DisplayMember = "";
            foreach (ShelfBook book in books) list.Items.Add(book);
            list.SelectedIndexChanged += delegate { UpdateDetails(); };
            list.DoubleClick += delegate { OpenSelected(); };
            Controls.Add(list);

            details = new Label();
            details.BorderStyle = BorderStyle.FixedSingle;
            details.SetBounds(16, 242, 498, 38);
            details.AutoEllipsis = true;
            Controls.Add(details);

            var btnOpen = new Button(); btnOpen.Text = "打开"; btnOpen.SetBounds(242, 292, 80, 28);
            btnOpen.Click += delegate { OpenSelected(); };
            var btnRemove = new Button(); btnRemove.Text = "移除"; btnRemove.SetBounds(332, 292, 80, 28);
            btnRemove.Click += delegate { RemoveSelected(); };
            var btnClose = new Button(); btnClose.Text = "关闭"; btnClose.SetBounds(422, 292, 80, 28);
            btnClose.DialogResult = DialogResult.Cancel;
            Controls.Add(btnOpen);
            Controls.Add(btnRemove);
            Controls.Add(btnClose);
            CancelButton = btnClose;

            int selectedIndex = -1;
            for (int i = 0; i < books.Count; i++)
            {
                if (string.Equals(books[i].Path, currentFile, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIndex = i;
                    break;
                }
            }
            list.SelectedIndex = selectedIndex >= 0 ? selectedIndex : (list.Items.Count > 0 ? 0 : -1);
        }

        private void UpdateDetails()
        {
            ShelfBook book = list.SelectedItem as ShelfBook;
            if (book == null) { details.Text = ""; return; }
            details.Text = "路径：" + book.Path + (File.Exists(book.Path) ? "" : "  （文件不存在）");
        }

        private void OpenSelected()
        {
            ShelfBook book = list.SelectedItem as ShelfBook;
            if (book == null) return;
            SelectedBook = book;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void RemoveSelected()
        {
            int i = list.SelectedIndex;
            if (i < 0) return;
            ShelfBook book = list.SelectedItem as ShelfBook;
            if (book == null) return;
            if (MessageBox.Show(this, "确定从书架移除《" + System.IO.Path.GetFileName(book.Path) + "》吗？", "移除书籍", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            books.Remove(book);
            list.Items.RemoveAt(i);
            if (list.Items.Count > 0) list.SelectedIndex = Math.Min(i, list.Items.Count - 1);
            else UpdateDetails();
        }
    }

    /// <summary>设置对话框：字体、字号、背景色（可透明）、文字颜色（单行模式，高度由字号决定）</summary>
    class SettingsDialog : Form
    {
        public Font SelectedFont { get; private set; }
        public Color BackgroundColor { get; private set; }
        public Color TextColor { get; private set; }
        public bool Transparent { get; private set; }

        private readonly ComboBox cmbFont;
        private readonly NumericUpDown numSize;
        private readonly Panel pnlBack;
        private readonly Panel pnlFore;
        private readonly Label lblBack;
        private readonly Label lblFore;
        private readonly CheckBox chkTrans;
        private readonly ToolTip tips;
        private Color back, fore;

        public SettingsDialog(Font currentFont, Color currentBack, Color currentFore, bool currentTransparent)
        {
            back = currentBack; fore = currentFore;
            Text = "设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(320, 230);
            Font = new Font("微软雅黑", 9f);

            cmbFont = new ComboBox();
            cmbFont.DropDownStyle = ComboBoxStyle.DropDownList;
            using (var fc = new InstalledFontCollection())
            {
                foreach (FontFamily ff in fc.Families)
                    cmbFont.Items.Add(ff.Name);
            }
            cmbFont.SelectedItem = currentFont.FontFamily.Name;
            if (cmbFont.SelectedIndex < 0) cmbFont.SelectedIndex = 0;

            numSize = new NumericUpDown();
            numSize.Minimum = 8; numSize.Maximum = 80;
            float fs = currentFont.SizeInPoints;
            if (fs < 8) fs = 8;
            if (fs > 80) fs = 80;
            numSize.Value = (decimal)fs;

            pnlBack = new Panel();
            pnlBack.BackColor = back;
            pnlBack.BorderStyle = BorderStyle.FixedSingle;
            pnlBack.Cursor = Cursors.Hand;
            pnlBack.Click += delegate { PickBackgroundColor(); };

            pnlFore = new Panel();
            pnlFore.BackColor = fore;
            pnlFore.BorderStyle = BorderStyle.FixedSingle;
            pnlFore.Cursor = Cursors.Hand;
            pnlFore.Click += delegate { PickTextColor(); };

            var btnOk = new Button(); btnOk.Text = "确定"; btnOk.DialogResult = DialogResult.OK;
            var btnCancel = new Button(); btnCancel.Text = "取消"; btnCancel.DialogResult = DialogResult.Cancel;
            AcceptButton = btnOk;
            CancelButton = btnCancel;

            int x = 16, y = 16, lw = 90;
            Controls.Add(MakeLabel("字体", x, y + 3));
            cmbFont.SetBounds(x + lw, y, 190, 24); Controls.Add(cmbFont); y += 32;
            Controls.Add(MakeLabel("字号", x, y + 3));
            numSize.SetBounds(x + lw, y, 90, 24); Controls.Add(numSize); y += 32;

            // 色块只有 44x24，且“文字颜色”是白色时几乎和对话框底色一样，
            // 因此标签本身也做成可点击的，避免用户点了“文字颜色”几个字却毫无反应。
            lblBack = MakeLabel("背景色", x, y + 3);
            lblBack.Click += delegate { PickBackgroundColor(); };
            Controls.Add(lblBack);
            pnlBack.SetBounds(x + lw, y, 44, 24); Controls.Add(pnlBack);
            chkTrans = new CheckBox();
            chkTrans.Text = "透明背景";
            chkTrans.Checked = currentTransparent;
            chkTrans.SetBounds(x + lw + 54, y + 2, 110, 20);
            chkTrans.CheckedChanged += delegate { SetBackColorEnabled(!chkTrans.Checked); };
            SetBackColorEnabled(!currentTransparent);
            Controls.Add(chkTrans); y += 32;

            lblFore = MakeLabel("文字颜色", x, y + 3);
            lblFore.Click += delegate { PickTextColor(); };
            Controls.Add(lblFore);
            pnlFore.SetBounds(x + lw, y, 44, 24); Controls.Add(pnlFore);
            y += 40;

            tips = new ToolTip();
            tips.SetToolTip(pnlBack, "点击选择背景色");
            tips.SetToolTip(lblBack, "点击选择背景色");
            tips.SetToolTip(pnlFore, "点击选择文字颜色（透明背景下同样有效）");
            tips.SetToolTip(lblFore, "点击选择文字颜色（透明背景下同样有效）");

            btnOk.SetBounds(120, y + 8, 80, 30);
            btnCancel.SetBounds(210, y + 8, 80, 30);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);

            FormClosing += delegate
            {
                if (DialogResult == DialogResult.OK)
                {
                    string fn = cmbFont.SelectedItem as string;
                    if (string.IsNullOrEmpty(fn)) fn = currentFont.FontFamily.Name;
                    SelectedFont = new Font(fn, (float)numSize.Value);
                    BackgroundColor = back;
                    TextColor = fore;
                    Transparent = chkTrans.Checked;
                }
            };
        }

        private static Label MakeLabel(string text, int x, int y)
        {
            var l = new Label();
            l.Text = text;
            l.SetBounds(x, y, 90, 20);
            return l;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tips != null) tips.Dispose();
            base.Dispose(disposing);
        }

        private void PickBackgroundColor()
        {
            SelectColor(delegate(Color color) { back = color; pnlBack.BackColor = color; }, back);
        }

        private void PickTextColor()
        {
            SelectColor(delegate(Color color) { fore = color; pnlFore.BackColor = color; }, fore);
        }

        /// <summary>透明模式没有背景色：色块与标签一起置灰，避免点上去毫无反应。</summary>
        private void SetBackColorEnabled(bool enabled)
        {
            pnlBack.Enabled = enabled;
            lblBack.Enabled = enabled;
            pnlBack.Cursor = enabled ? Cursors.Hand : Cursors.Default;
        }

        private void SelectColor(Action<Color> applyColor, Color currentColor)
        {
            using (var dialog = new ColorDialog())
            {
                dialog.Color = currentColor;
                dialog.FullOpen = true;
                if (dialog.ShowDialog(this) == DialogResult.OK) applyColor(dialog.Color);
            }
        }
    }

    /// <summary>跳转到指定行对话框</summary>
    class GoToLineDialog : Form
    {
        public int TargetLine = -1; // 0-based

        private readonly TextBox tb;
        private readonly int total;

        public GoToLineDialog(int currentOneBased, int totalLines)
        {
            total = totalLines;
            Text = "跳转到指定行";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(310, 140);
            Font = new Font("微软雅黑", 9f);

            var lbl = new Label();
            lbl.Text = "当前第 " + currentOneBased + " 行，共 " + totalLines + " 行。\n请输入要跳转的行号（1-" + totalLines + "）：";
            lbl.SetBounds(16, 12, 280, 36);
            Controls.Add(lbl);

            tb = new TextBox();
            tb.SetBounds(16, 54, 150, 24);
            tb.KeyPress += delegate(object s, KeyPressEventArgs e)
            {
                if (!char.IsDigit(e.KeyChar) && e.KeyChar != '\b' && e.KeyChar != (char)22 /*Ctrl+V*/)
                    e.Handled = true;
            };
            Controls.Add(tb);

            var btnOk = new Button(); btnOk.Text = "确定"; btnOk.SetBounds(180, 52, 56, 28);
            var btnCancel = new Button(); btnCancel.Text = "取消"; btnCancel.SetBounds(242, 52, 56, 28);
            btnOk.Click += delegate
            {
                int n;
                if (!int.TryParse(tb.Text, out n) || n < 1 || n > total)
                {
                    MessageBox.Show(this, "请输入 1-" + total + " 之间的行号。", "跳转", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                TargetLine = n - 1;
                DialogResult = DialogResult.OK;
                Close();
            };
            btnCancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            AcceptButton = btnOk;
            CancelButton = btnCancel;
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
            tb.Focus();
        }
    }

    /// <summary>自动跳转频率对话框：极简，只显示一行 "N秒跳一行"，填入整数后点确定</summary>
    class AutoJumpDialog : Form
    {
        public int Seconds { get; private set; }

        public AutoJumpDialog(int currentSeconds)
        {
            Text = "自动跳转";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(240, 112);
            Font = new Font("微软雅黑", 9f);

            var tb = new TextBox();
            tb.SetBounds(16, 18, 70, 24);
            tb.Text = (currentSeconds > 0 ? currentSeconds : 5).ToString();
            tb.KeyPress += delegate(object s, KeyPressEventArgs e)
            {
                if (!char.IsDigit(e.KeyChar) && e.KeyChar != '\b' && e.KeyChar != (char)22 /*Ctrl+V*/)
                    e.Handled = true;
            };
            Controls.Add(tb);

            var lbl = new Label();
            lbl.Text = "秒跳一行";
            lbl.SetBounds(94, 22, 80, 20);
            Controls.Add(lbl);

            var btnOk = new Button(); btnOk.Text = "确定"; btnOk.SetBounds(50, 60, 60, 28);
            var btnCancel = new Button(); btnCancel.Text = "取消"; btnCancel.SetBounds(122, 60, 60, 28);
            btnOk.Click += delegate
            {
                int n;
                if (!int.TryParse(tb.Text, out n) || n < 1)
                {
                    MessageBox.Show(this, "请输入正整数（至少 1 秒）。", "自动跳转", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Seconds = n;
                DialogResult = DialogResult.OK;
                Close();
            };
            btnCancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            AcceptButton = btnOk;
            CancelButton = btnCancel;
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
            tb.Focus();
            tb.SelectAll();
        }
    }

    /// <summary>
    /// 秒数设置对话框：极简，只显示一行 "N{单位文本}"（如“3秒后自动隐藏”），填入整数后点确定。
    /// allowZero=true 时允许填 0，表示“不启用该项”。
    /// </summary>
    class SecondsDialog : Form
    {
        public int Seconds { get; private set; }

        public SecondsDialog(string title, string unitText, int currentSeconds)
            : this(title, unitText, currentSeconds, false, title)
        {
        }

        public SecondsDialog(string title, string unitText, int currentSeconds, bool allowZero, string warningTitle)
        {
            this.allowZero = allowZero;
            this.warningTitle = warningTitle;
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(260, 112);
            Font = new Font("微软雅黑", 9f);

            var tb = new TextBox();
            tb.SetBounds(16, 18, 70, 24);
            tb.Text = (allowZero || currentSeconds > 0 ? currentSeconds : 3).ToString();
            tb.KeyPress += delegate(object s, KeyPressEventArgs e)
            {
                if (!char.IsDigit(e.KeyChar) && e.KeyChar != '\b' && e.KeyChar != (char)22 /*Ctrl+V*/)
                    e.Handled = true;
            };
            Controls.Add(tb);

            var lbl = new Label();
            lbl.Text = unitText;
            lbl.AutoSize = true;
            lbl.SetBounds(94, 22, 150, 20);
            Controls.Add(lbl);

            var btnOk = new Button(); btnOk.Text = "确定"; btnOk.SetBounds(60, 60, 60, 28);
            var btnCancel = new Button(); btnCancel.Text = "取消"; btnCancel.SetBounds(132, 60, 60, 28);
            btnOk.Click += delegate
            {
                int n;
                int min = allowZero ? 0 : 1;
                if (!int.TryParse(tb.Text, out n) || n < min)
                {
                    MessageBox.Show(this, allowZero ? "请输入 0 或正整数。" : "请输入正整数（至少 1 秒）。",
                        warningTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Seconds = n;
                DialogResult = DialogResult.OK;
                Close();
            };
            btnCancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            AcceptButton = btnOk;
            CancelButton = btnCancel;
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
            tb.Focus();
            tb.SelectAll();
        }

        private readonly bool allowZero;
        private readonly string warningTitle;
    }
}
