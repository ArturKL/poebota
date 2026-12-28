using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;
using Tesseract;
using ImageFormat = System.Drawing.Imaging.ImageFormat;

namespace PoEBot.Game.Windows;

public sealed class WindowsGameScreenReader : IGameScreenReader, IDisposable
{
    private readonly WindowsGameOptions _options;
    private readonly CurrencyCatalog _catalog;
    private readonly ILogger<WindowsGameScreenReader> _logger;
    private readonly object _ocrGate = new();
    private TesseractEngine? _engine;
    private bool _dpiInitialized;

    public WindowsGameScreenReader(
        WindowsGameOptions options,
        ILogger<WindowsGameScreenReader> logger)
    {
        _options = options;
        _logger = logger;
        _catalog = CurrencyCatalog.LoadDefault();
        EnsureDpiAwareness();
    }

    public Task<GameHostCheck> CheckHostAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Environment.UserInteractive)
        {
            return Task.FromResult(new GameHostCheck(GameHostState.DesktopUnavailable, TravelStopCode.DesktopUnavailable));
        }

        var window = FindGameWindow();
        if (window.Handle == nint.Zero)
        {
            return Task.FromResult(new GameHostCheck(GameHostState.WindowMissing, TravelStopCode.GameUnavailable));
        }

        if (IsIconic(window.Handle))
        {
            return Task.FromResult(new GameHostCheck(GameHostState.DesktopUnavailable, TravelStopCode.GameWindowNotForeground));
        }

        if (!TryGetClientGeometry(window.Handle, out var geometry) ||
            geometry.Width < _options.MinimumClientWidth ||
            geometry.Height < _options.MinimumClientHeight)
        {
            return Task.FromResult(new GameHostCheck(GameHostState.UnsupportedDisplay, TravelStopCode.UnsupportedDisplay));
        }

        return Task.FromResult(new GameHostCheck(GameHostState.Ready, TravelStopCode.None));
    }

    public async Task<GameObservationResult> WaitForOfferAsync(
        TravelExpectation expectedOffer,
        bool allowReadOnlyHover,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedOffer);
        if (!Environment.UserInteractive)
        {
            return Fail(TravelStopCode.DesktopUnavailable);
        }

        var deadline = Environment.TickCount64 + Math.Max(100, (long)timeout.TotalMilliseconds);
        var hoverAttempted = false;
        var lastObservation = new GameOfferObservation(false, false, null, null, null, null, null);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var window = FindGameWindow();
            if (window.Handle == nint.Zero)
            {
                if (Environment.TickCount64 >= deadline)
                {
                    return Fail(TravelStopCode.GameUnavailable);
                }

                await Task.Delay(_options.PollIntervalMilliseconds, cancellationToken);
                continue;
            }

            if (!TryGetClientGeometry(window.Handle, out var geometry))
            {
                return Fail(TravelStopCode.UnsupportedDisplay);
            }

            if (geometry.Width < _options.MinimumClientWidth ||
                geometry.Height < _options.MinimumClientHeight)
            {
                return Fail(TravelStopCode.UnsupportedDisplay);
            }

            if (!IsForeground(window.Handle))
            {
                ActivateWindow(window.Handle);
                var foregroundDeadline = Environment.TickCount64 +
                                         Math.Clamp(_options.ForegroundWaitMilliseconds, 100, 10_000);
                while (!IsForeground(window.Handle) && Environment.TickCount64 < foregroundDeadline)
                {
                    await Task.Delay(100, cancellationToken);
                }

                if (!IsForeground(window.Handle))
                {
                    return Fail(TravelStopCode.GameWindowNotForeground);
                }
            }

            using var frame = CaptureClient(window.Handle, geometry);
            var purple = DetectPurple(frame.Bitmap);
            var text = ReadText(frame.Bitmap);
            if (_options.SaveDiagnostics)
            {
                SaveDiagnostics(frame.Bitmap, text);
            }

            var observation = GameOfferTextParser.Parse(text, expectedOffer, purple.Detected, _catalog);
            lastObservation = observation;

            if (observation.MerchantDetected && observation.PurpleHighlightDetected)
            {
                var fieldsComplete = FieldsComplete(expectedOffer, observation);
                if (fieldsComplete)
                {
                    return new GameObservationResult(observation, TravelStopCode.None);
                }

                if (allowReadOnlyHover && !hoverAttempted && purple.Region is not null)
                {
                    if (!IsForeground(window.Handle))
                    {
                        return Fail(TravelStopCode.FocusLost);
                    }

                    var point = new System.Drawing.Point(
                        geometry.Origin.X + purple.Region.Value.X + purple.Region.Value.Width / 2,
                        geometry.Origin.Y + purple.Region.Value.Y + purple.Region.Value.Height / 2);
                    SetCursorPos(point.X, point.Y);
                    hoverAttempted = true;
                    await Task.Delay(_options.HoverDelayMilliseconds, cancellationToken);
                    continue;
                }

                if (!allowReadOnlyHover)
                {
                    return new GameObservationResult(observation, TravelStopCode.VerificationUnavailable);
                }

                return new GameObservationResult(observation, TravelStopCode.None);
            }

            if (Environment.TickCount64 >= deadline)
            {
                return lastObservation.MerchantDetected
                    ? new GameObservationResult(lastObservation, TravelStopCode.HighlightMissing)
                    : new GameObservationResult(lastObservation, TravelStopCode.OperationTimedOut);
            }

            await Task.Delay(_options.PollIntervalMilliseconds, cancellationToken);
        }
    }

    public void Dispose()
    {
        lock (_ocrGate)
        {
            _engine?.Dispose();
            _engine = null;
        }
    }

    private static bool FieldsComplete(TravelExpectation expected, GameOfferObservation observation)
    {
        if (!string.IsNullOrWhiteSpace(expected.ItemName) && string.IsNullOrWhiteSpace(observation.ItemName))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(expected.BaseType) && string.IsNullOrWhiteSpace(observation.BaseType))
        {
            return false;
        }

        return observation.PriceAmount is not null &&
               !string.IsNullOrWhiteSpace(observation.CurrencyId) &&
               observation.GoldFee is not null;
    }

    private GameObservationResult Fail(TravelStopCode code) =>
        new(new GameOfferObservation(false, false, null, null, null, null, null), code);

    private string ReadText(Bitmap bitmap)
    {
        lock (_ocrGate)
        {
            try
            {
                _engine ??= CreateEngine();
                using var stream = new MemoryStream();
                bitmap.Save(stream, ImageFormat.Png);
                using var pix = Pix.LoadFromMemory(stream.ToArray());
                using var page = _engine.Process(pix, PageSegMode.Auto);
                return page.GetText() ?? string.Empty;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Game OCR failed with {ExceptionType}.",
                    exception.GetType().Name);
                return string.Empty;
            }
        }
    }

    private TesseractEngine CreateEngine()
    {
        var tessdata = Path.IsPathRooted(_options.TessdataDirectory)
            ? _options.TessdataDirectory
            : Path.Combine(AppContext.BaseDirectory, _options.TessdataDirectory);
        if (!File.Exists(Path.Combine(tessdata, "eng.traineddata")))
        {
            throw new InvalidOperationException("The English Tesseract data file is missing.");
        }

        return new TesseractEngine(tessdata, "eng", EngineMode.Default);
    }

    private void SaveDiagnostics(Bitmap bitmap, string text)
    {
        try
        {
            var directory = string.IsNullOrWhiteSpace(_options.DiagnosticsDirectory)
                ? Path.Combine(AppContext.BaseDirectory, ".data", "travel-diagnostics")
                : Path.GetFullPath(_options.DiagnosticsDirectory);
            Directory.CreateDirectory(directory);
            var stem = $"game-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}";
            bitmap.Save(Path.Combine(directory, stem + ".png"), ImageFormat.Png);
            File.WriteAllText(Path.Combine(directory, stem + ".txt"), text, Encoding.UTF8);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                "Game diagnostics were not saved due to {ExceptionType}.",
                exception.GetType().Name);
        }
    }

    private PurpleDetection DetectPurple(Bitmap bitmap)
    {
        var rectangle = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            var bytes = new byte[stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            var x0 = bitmap.Width * 15 / 100;
            var x1 = bitmap.Width * 85 / 100;
            var y0 = bitmap.Height * 10 / 100;
            var y1 = bitmap.Height * 92 / 100;
            var count = 0;
            var minX = bitmap.Width;
            var minY = bitmap.Height;
            var maxX = -1;
            var maxY = -1;

            for (var y = y0; y < y1; y++)
            {
                var row = y * stride;
                for (var x = x0; x < x1; x++)
                {
                    var index = row + x * 4;
                    var blue = bytes[index];
                    var green = bytes[index + 1];
                    var red = bytes[index + 2];
                    if (blue < _options.PurpleMinBlue ||
                        red < _options.PurpleMinRed ||
                        blue <= green * _options.PurpleBlueOverGreen ||
                        red <= green * _options.PurpleRedOverGreen)
                    {
                        continue;
                    }

                    count++;
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }

            if (count < _options.PurpleMinPixelCount || maxX < minX || maxY < minY)
            {
                return new PurpleDetection(false, null);
            }

            return new PurpleDetection(
                true,
                Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1));
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private CapturedFrame CaptureClient(nint windowHandle, ClientGeometry geometry)
    {
        var bitmap = new Bitmap(geometry.Width, geometry.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        var captured = false;

        var windowRect = new RECT();
        if (GetWindowRect(windowHandle, out windowRect))
        {
            var width = windowRect.Right - windowRect.Left;
            var height = windowRect.Bottom - windowRect.Top;
            if (width > 0 && height > 0)
            {
                using var full = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                using var fullGraphics = Graphics.FromImage(full);
                var hdc = fullGraphics.GetHdc();
                try
                {
                    captured = PrintWindow(windowHandle, hdc, 2);
                }
                finally
                {
                    fullGraphics.ReleaseHdc(hdc);
                }

                if (captured)
                {
                    var crop = new Rectangle(
                        geometry.Origin.X - windowRect.Left,
                        geometry.Origin.Y - windowRect.Top,
                        geometry.Width,
                        geometry.Height);
                    if (crop.X >= 0 && crop.Y >= 0 &&
                        crop.Right <= width && crop.Bottom <= height)
                    {
                        graphics.DrawImage(full, 0, 0, crop, GraphicsUnit.Pixel);
                    }
                    else
                    {
                        captured = false;
                    }
                }
            }
        }

        if (!captured)
        {
            graphics.CopyFromScreen(
                geometry.Origin,
                System.Drawing.Point.Empty,
                new Size(geometry.Width, geometry.Height),
                CopyPixelOperation.SourceCopy);
        }

        return new CapturedFrame(bitmap, geometry);
    }

    private GameWindow FindGameWindow()
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(_options.ProcessName);
        }
        catch (InvalidOperationException)
        {
            return default;
        }

        foreach (var process in processes)
        {
            using (process)
            {
                var handle = process.MainWindowHandle;
                if (handle == nint.Zero || !IsWindowVisible(handle))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(_options.WindowClassName) &&
                    !string.Equals(GetWindowClass(handle), _options.WindowClassName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(_options.WindowTitle) &&
                    !process.MainWindowTitle.Contains(_options.WindowTitle, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return new GameWindow(handle, process.Id, process.MainWindowTitle);
            }
        }

        return default;
    }

    private bool TryGetClientGeometry(nint windowHandle, out ClientGeometry geometry)
    {
        geometry = default;
        if (!GetClientRect(windowHandle, out var client))
        {
            return false;
        }

        var width = client.Right - client.Left;
        var height = client.Bottom - client.Top;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        var origin = new POINT { X = 0, Y = 0 };
        if (!ClientToScreen(windowHandle, ref origin))
        {
            return false;
        }

        geometry = new ClientGeometry(width, height, new System.Drawing.Point(origin.X, origin.Y));
        return true;
    }

    private void ActivateWindow(nint handle)
    {
        EnsureDpiAwareness();

        var currentThread = GetCurrentThreadId();
        var foreground = GetForegroundWindow();
        var foregroundThread = foreground != nint.Zero ? GetWindowThreadProcessId(foreground, out _) : 0;
        var targetThread = GetWindowThreadProcessId(handle, out _);
        var attachedToForeground = false;
        var attachedToTarget = false;
        try
        {
            if (foregroundThread != 0 && foregroundThread != currentThread)
            {
                attachedToForeground = AttachThreadInput(currentThread, foregroundThread, true);
            }

            if (targetThread != 0 && targetThread != currentThread)
            {
                attachedToTarget = AttachThreadInput(currentThread, targetThread, true);
            }

            BringWindowToTop(handle);
            SetForegroundWindow(handle);
            SetFocus(handle);
        }
        finally
        {
            if (attachedToTarget)
            {
                AttachThreadInput(currentThread, targetThread, false);
            }

            if (attachedToForeground)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    private void EnsureDpiAwareness()
    {
        if (_dpiInitialized)
        {
            return;
        }

        _dpiInitialized = true;
        try
        {
            SetProcessDpiAwarenessContext(new nint(-4));
        }
        catch (EntryPointNotFoundException)
        {
            // Older Windows versions do not expose per-monitor v2; coordinates still work on the primary display.
        }
    }

    private static string GetWindowClass(nint windowHandle)
    {
        var builder = new StringBuilder(256);
        return GetClassName(windowHandle, builder, builder.Capacity) > 0
            ? builder.ToString()
            : string.Empty;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(nint hwnd, nint hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessDpiAwarenessContext(nint dpiContext);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hWnd);

    private static bool IsForeground(nint handle) => GetForegroundWindow() == handle;

    private readonly record struct GameWindow(nint Handle, int ProcessId, string Title);

    private readonly record struct ClientGeometry(int Width, int Height, System.Drawing.Point Origin);

    private readonly record struct PurpleDetection(bool Detected, Rectangle? Region);

    private sealed class CapturedFrame : IDisposable
    {
        public CapturedFrame(Bitmap bitmap, ClientGeometry geometry)
        {
            Bitmap = bitmap;
            Geometry = geometry;
        }

        public Bitmap Bitmap { get; }
        public ClientGeometry Geometry { get; }

        public void Dispose() => Bitmap.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }
}
