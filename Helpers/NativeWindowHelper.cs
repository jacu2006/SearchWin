using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SearchWin.Helpers;

public static class NativeWindowHelper
{
    private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_MAINWINDOW = 2; // Mica estándar de Windows 11

    private const int WM_GETMINMAXINFO = 0x0024;
    private const int WM_NCCALCSIZE = 0x0083;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    private const int GWL_STYLE = -16;
    private const int WS_CAPTION = 0x00C00000;
    private const int WS_SYSMENU = 0x00080000;
    private const int WS_THICKFRAME = 0x00040000;
    private const int WS_MINIMIZEBOX = 0x00020000;
    private const int WS_MAXIMIZEBOX = 0x00010000;

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const int SW_MAXIMIZE = 3;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;

    private const uint ABM_GETSTATE = 0x00000004;
    private const uint ABM_GETTASKBARPOS = 0x00000005;
    private const int ABS_AUTOHIDE = 0x0000001;
    private const uint ABE_LEFT = 0;
    private const uint ABE_TOP = 1;
    private const uint ABE_RIGHT = 2;
    private const uint ABE_BOTTOM = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(
        int nLeftRect, int nTopRect, int nRightRect, int nBottomRect,
        int nWidthEllipse, int nHeightEllipse);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public static void MinimizeWindow(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
            ShowWindow(hwnd, SW_MINIMIZE);
        else
            window.WindowState = WindowState.Minimized;
    }

    public static void ToggleMaximizeWindow(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
            ShowWindow(hwnd, window.WindowState == WindowState.Maximized ? SW_RESTORE : SW_MAXIMIZE);
        else
            window.WindowState = window.WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
    }

    /// <summary>
    /// Devuelve la posición actual del cursor en DIPs relativos al área cliente de la ventana.
    /// Funciona de forma fiable incluso sobre HWNDs hijos (WebView2) o en el píxel 0 del borde de pantalla.
    /// </summary>
    public static bool TryGetCursorPositionInDips(Window window, out System.Windows.Point dipPoint)
    {
        dipPoint = default;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || !GetCursorPos(out POINT pt) || !ScreenToClient(hwnd, ref pt))
            return false;

        var source = PresentationSource.FromVisual(window);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        dipPoint = new System.Windows.Point(pt.X / scaleX, pt.Y / scaleY);
        return true;
    }

    /// <summary>
    /// Configura el hook Win32 para maximizar respetando la barra de tareas y habilita
    /// las animaciones nativas DWM de Windows 11 (minimizar/maximizar/restaurar) sin dibujar botones duplicados.
    /// </summary>
    public static void AttachWorkAreaMaximizeHook(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProc);

        // Activa WS_CAPTION + WS_THICKFRAME + WS_MINIMIZEBOX + WS_MAXIMIZEBOX sin WS_SYSMENU
        // para habilitar las animaciones DWM nativas sin renderizar botones nativos detrás de XAML.
        int style = GetWindowLong(hwnd, GWL_STYLE);
        style |= WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX;
        style &= ~WS_SYSMENU;
        SetWindowLong(hwnd, GWL_STYLE, style);

        int disableTransitions = 0;
        DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref disableTransitions, sizeof(int));

        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED);
    }

    internal static Thickness MonitorInsets(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST), ref info))
            return new Thickness(0);

        // Windows puede extender el marco de redimensionado fuera del monitor.
        var bounds = info.rcMonitor;
        var first = window.PointFromScreen(new Point(bounds.Left, bounds.Top));
        var last = window.PointFromScreen(new Point(bounds.Right, bounds.Bottom));
        return new Thickness(Math.Max(0, first.X), Math.Max(0, first.Y),
            Math.Max(0, window.ActualWidth - last.X), Math.Max(0, window.ActualHeight - last.Y));
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_NCCALCSIZE && wParam != IntPtr.Zero)
        {
            // Elimina completamente el área no-cliente nativa manteniendo las animaciones DWM de WS_CAPTION
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WM_GETMINMAXINFO)
        {
            IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(monitor, ref monitorInfo))
                {
                    var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                    bool fullScreen = HwndSource.FromHwnd(hwnd)?.RootVisual is MainWindow { IsBrowserFullScreen: true };
                    var rcWork = fullScreen ? monitorInfo.rcMonitor : monitorInfo.rcWork;
                    var rcMonitor = monitorInfo.rcMonitor;

                    mmi.ptMaxPosition.X = Math.Abs(rcWork.Left - rcMonitor.Left);
                    mmi.ptMaxPosition.Y = Math.Abs(rcWork.Top - rcMonitor.Top);
                    mmi.ptMaxSize.X = Math.Abs(rcWork.Right - rcWork.Left);
                    mmi.ptMaxSize.Y = Math.Abs(rcWork.Bottom - rcWork.Top);

                    // Si la barra de tareas está en modo auto-ocultar, rcWork == rcMonitor y Windows
                    // bloquea la barra si la ventana ocupa exactamente el 100% del monitor.
                    // Reservar 2 px en el borde de la barra permite que Windows la despliegue al pasar el cursor.
                    bool workEqualsMonitor =
                        rcWork.Left == rcMonitor.Left &&
                        rcWork.Top == rcMonitor.Top &&
                        rcWork.Right == rcMonitor.Right &&
                        rcWork.Bottom == rcMonitor.Bottom;

                    if (!fullScreen && workEqualsMonitor && TryGetAutoHideTaskbarEdge(out uint edge))
                    {
                        const int taskbarTriggerMargin = 2;
                        switch (edge)
                        {
                            case ABE_LEFT:
                                mmi.ptMaxPosition.X += taskbarTriggerMargin;
                                mmi.ptMaxSize.X -= taskbarTriggerMargin;
                                break;
                            case ABE_TOP:
                                mmi.ptMaxPosition.Y += taskbarTriggerMargin;
                                mmi.ptMaxSize.Y -= taskbarTriggerMargin;
                                break;
                            case ABE_RIGHT:
                                mmi.ptMaxSize.X -= taskbarTriggerMargin;
                                break;
                            default: // ABE_BOTTOM
                                mmi.ptMaxSize.Y -= taskbarTriggerMargin;
                                break;
                        }
                    }

                    Marshal.StructureToPtr(mmi, lParam, true);
                    if (fullScreen) handled = true;
                }
            }
        }

        return IntPtr.Zero;
    }

    private static bool TryGetAutoHideTaskbarEdge(out uint edge)
    {
        edge = ABE_BOTTOM;
        var stateData = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
        int state = (int)SHAppBarMessage(ABM_GETSTATE, ref stateData);
        if ((state & ABS_AUTOHIDE) == 0)
            return false;

        var posData = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
        if (SHAppBarMessage(ABM_GETTASKBARPOS, ref posData) != IntPtr.Zero)
        {
            edge = posData.uEdge;
        }

        return true;
    }

    /// <summary>
    /// Activa el modo oscuro, esquinas redondeadas nativas y el efecto Mica en Windows 11 (22H2+).
    /// Devuelve false en Windows 10 para aplicar un fondo sólido limpio como respaldo.
    /// </summary>
    public static bool TryEnableWindows11Mica(Window window, bool darkCaption = false)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return false;

        if (darkCaption && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            int border = 0x00353539;
            int caption = 0x00201C1C; // COLORREF (BGR) de la barra de título.
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        }

        int useDark = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));

        int cornerPreference = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPreference, sizeof(int));

        // Extiende el marco DWM a toda el área cliente para que Mica sea visible
        var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);

        int backdropType = DWMSBT_MAINWINDOW;
        int hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdropType, sizeof(int));

        if (hr == 0)
        {
            window.Background = Brushes.Transparent;
            var source = HwndSource.FromHwnd(hwnd);
            if (source?.CompositionTarget != null)
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Aplica esquinas redondeadas reales al HWND nativo de WebView2 respetando la escala DPI.
    /// </summary>
    public static void ApplyRoundedCornersToHwnd(
        IntPtr hwnd, Visual dpiReference, double widthDip, double heightDip, double cornerRadiusDip)
    {
        if (hwnd == IntPtr.Zero || widthDip <= 0 || heightDip <= 0) return;

        if (cornerRadiusDip <= 0)
        {
            // En modo borde a borde (Edge-to-Edge), elimina cualquier región redondeada previa
            SetWindowRgn(hwnd, IntPtr.Zero, true);
            return;
        }

        var source = PresentationSource.FromVisual(dpiReference);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        int pixelW = (int)Math.Round(widthDip * scaleX);
        int pixelH = (int)Math.Round(heightDip * scaleY);

        // Win32 espera el diámetro de la elipse (radio * 2)
        int ellipseW = (int)Math.Round(cornerRadiusDip * 2 * scaleX);
        int ellipseH = (int)Math.Round(cornerRadiusDip * 2 * scaleY);

        IntPtr region = CreateRoundRectRgn(0, 0, pixelW + 1, pixelH + 1, ellipseW, ellipseH);
        if (region == IntPtr.Zero) return;

        // Si SetWindowRgn tiene éxito, Windows asume la propiedad del handle y lo libera automáticamente.
        if (SetWindowRgn(hwnd, region, true) == 0)
        {
            DeleteObject(region);
        }
    }

    #region Cifrado DPAPI de usuario actual (crypt32.dll)

    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    /// <summary>
    /// Cifra texto plano usando Windows DPAPI vinculado al usuario actual y lo devuelve en Base64.
    /// </summary>
    public static string ProtectStringForCurrentUser(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
            return string.Empty;

        byte[] plainBytes = System.Text.Encoding.UTF8.GetBytes(plainText);
        var inBlob = new DATA_BLOB
        {
            cbData = plainBytes.Length,
            pbData = Marshal.AllocHGlobal(plainBytes.Length)
        };

        try
        {
            Marshal.Copy(plainBytes, 0, inBlob.pbData, plainBytes.Length);
            if (!CryptProtectData(ref inBlob, "SearchWinSyncToken", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CRYPTPROTECT_UI_FORBIDDEN, out DATA_BLOB outBlob))
            {
                return string.Empty;
            }

            try
            {
                byte[] cipherBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, cipherBytes, 0, outBlob.cbData);
                return Convert.ToBase64String(cipherBytes);
            }
            finally
            {
                if (outBlob.pbData != IntPtr.Zero)
                    LocalFree(outBlob.pbData);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
        }
    }

    /// <summary>
    /// Descifra una cadena Base64 protegida con Windows DPAPI para el usuario actual.
    /// </summary>
    public static string UnprotectStringForCurrentUser(string base64CipherText)
    {
        if (string.IsNullOrWhiteSpace(base64CipherText))
            return string.Empty;

        byte[] cipherBytes;
        try
        {
            cipherBytes = Convert.FromBase64String(base64CipherText);
        }
        catch
        {
            return string.Empty;
        }

        var inBlob = new DATA_BLOB
        {
            cbData = cipherBytes.Length,
            pbData = Marshal.AllocHGlobal(cipherBytes.Length)
        };

        try
        {
            Marshal.Copy(cipherBytes, 0, inBlob.pbData, cipherBytes.Length);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CRYPTPROTECT_UI_FORBIDDEN, out DATA_BLOB outBlob))
            {
                return string.Empty;
            }

            try
            {
                byte[] plainBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);
                return System.Text.Encoding.UTF8.GetString(plainBytes);
            }
            finally
            {
                if (outBlob.pbData != IntPtr.Zero)
                    LocalFree(outBlob.pbData);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
        }
    }

    #endregion
}
