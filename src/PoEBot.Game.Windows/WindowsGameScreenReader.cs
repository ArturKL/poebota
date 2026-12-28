using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        var merchantSeen = false;
        Rectangle? highlight = null;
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
            var titleText = string.Empty;
            if (!merchantSeen)
            {
                merchantSeen = GameOfferTextParser.ContainsMerchant(text);
                if (!merchantSeen)
                {
                    titleText = ReadTitleText(frame.Bitmap);
                    merchantSeen = GameOfferTextParser.ContainsMerchant(titleText);
                }
            }

            if (merchantSeen && purple.Region is not null)
            {
                highlight ??= purple.Region;
            }

            var tooltipText = string.Empty;
            if (merchantSeen && hoverAttempted)
            {
                tooltipText = ReadTooltipText(frame.Bitmap, highlight!.Value);
            }

            if (_options.SaveDiagnostics)
            {
                SaveDiagnostics(
                    frame.Bitmap,
                    BuildDiagnostics(text, titleText, tooltipText));
            }

            var observation = GameOfferTextParser.Parse(
                text,
                tooltipText,
                expectedOffer,
                merchantSeen,
                highlight is not null,
                _catalog);
            lastObservation = observation;

            if (merchantSeen && highlight is not null)
            {
                var fieldsComplete = FieldsComplete(expectedOffer, observation);
                if (fieldsComplete)
                {
                    return new GameObservationResult(observation, TravelStopCode.None);
                }

                if (!allowReadOnlyHover)
                {
                    return new GameObservationResult(observation, TravelStopCode.VerificationUnavailable);
                }

                if (!hoverAttempted)
                {
                    if (!IsForeground(window.Handle))
                    {
                        return Fail(TravelStopCode.FocusLost);
                    }

                    var region = purple.Region ?? highlight.Value;
                    var point = new System.Drawing.Point(
                        geometry.Origin.X + region.X + region.Width / 2,
                        geometry.Origin.Y + region.Y + region.Height / 2);
                    if (!MovePointerForHover(point.X, point.Y))
                    {
                        return new GameObservationResult(observation, TravelStopCode.VerificationUnavailable);
                    }

                    hoverAttempted = true;
                    await Task.Delay(_options.HoverDelayMilliseconds, cancellationToken);
                    continue;
                }
            }

            if (Environment.TickCount64 >= deadline)
            {
                if (!merchantSeen)
                {
                    return new GameObservationResult(lastObservation, TravelStopCode.OperationTimedOut);
                }

                if (highlight is null)
                {
                    return new GameObservationResult(lastObservation, TravelStopCode.HighlightMissing);
                }

                return new GameObservationResult(lastObservation, TravelStopCode.OperationTimedOut);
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
                using var page = _engine.Process(pix, PageSegMode.SparseText);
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

    private string ReadTitleText(Bitmap bitmap)
    {
        var region = RelativeRegion(
            bitmap,
            _options.TitleCropLeft,
            _options.TitleCropTop,
            _options.TitleCropRight,
            _options.TitleCropBottom);
        if (region.Width < 8 || region.Height < 8)
        {
            return string.Empty;
        }

        var scale = Math.Clamp(_options.TitleTargetWidth / (double)region.Width, 2.0, 6.0);
        var builder = new StringBuilder();
        var variants = new (bool Gray, int? Threshold)[]
        {
            (true, 130),
            (true, 150),
            (true, 110),
            (false, null),
        };
        foreach (var (gray, threshold) in variants)
        {
            var text = ReadRegionText(bitmap, region, scale, gray, threshold, PageSegMode.SparseText);
            if (!string.IsNullOrWhiteSpace(text))
            {
                builder.Append('\n').Append(text);
            }

            if (GameOfferTextParser.ContainsMerchant(builder.ToString()))
            {
                break;
            }
        }

        return builder.ToString();
    }

    private string ReadTooltipText(Bitmap bitmap, Rectangle highlightRegion)
    {
        var hoverX = highlightRegion.X + highlightRegion.Width / 2;
        var hoverY = highlightRegion.Y + highlightRegion.Height / 2;
        var halfWidth = (int)Math.Round(
            bitmap.Width * Math.Clamp(_options.TooltipHorizontalHalfWidth, 0.05, 0.5));
        var verticalSpan = (int)Math.Round(
            bitmap.Height * Math.Clamp(_options.TooltipVerticalSpan, 0.05, 1.0));
        var left = Math.Max(0, hoverX - halfWidth);
        var right = Math.Min(bitmap.Width, hoverX + halfWidth);
        if (right - left < 8)
        {
            return string.Empty;
        }

        var scale = Math.Clamp(
            _options.TooltipScaleAt1920 * 1920.0 / bitmap.Width,
            2.0,
            5.0);
        var builder = new StringBuilder();
        var tolerance = Math.Max(8, bitmap.Height / 100);
        var upperTop = Math.Max(0, hoverY - verticalSpan);
        var upperBottom = Math.Min(bitmap.Height, hoverY + tolerance);
        if (upperBottom - upperTop >= 8)
        {
            var upper = Rectangle.FromLTRB(left, upperTop, right, upperBottom);
            builder.Append('\n')
                .Append(ReadRegionText(bitmap, upper, scale, false, null, PageSegMode.Auto));
            builder.Append('\n')
                .Append(ReadRegionText(bitmap, upper, scale, true, null, PageSegMode.Auto));
        }

        var lowerTop = Math.Max(0, hoverY - tolerance);
        var lowerBottom = Math.Min(bitmap.Height, hoverY + verticalSpan);
        if (lowerBottom - lowerTop >= 8)
        {
            var lower = Rectangle.FromLTRB(left, lowerTop, right, lowerBottom);
            builder.Append('\n')
                .Append(ReadRegionText(bitmap, lower, scale, false, null, PageSegMode.Auto));
            builder.Append('\n')
                .Append(ReadRegionText(bitmap, lower, scale, true, null, PageSegMode.Auto));
        }

        return builder.ToString();
    }

    private string ReadRegionText(
        Bitmap source,
        Rectangle region,
        double scale,
        bool grayAutocontrast,
        int? threshold,
        PageSegMode mode)
    {
        lock (_ocrGate)
        {
            try
            {
                _engine ??= CreateEngine();
                using var processed = PreprocessRegion(
                    source,
                    region,
                    scale,
                    grayAutocontrast,
                    threshold);
                using var stream = new MemoryStream();
                processed.Save(stream, ImageFormat.Png);
                using var pix = Pix.LoadFromMemory(stream.ToArray());
                using var page = _engine.Process(pix, mode);
                return page.GetText() ?? string.Empty;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Game OCR region failed with {ExceptionType}: {ExceptionMessage}",
                    exception.GetType().Name,
                    exception.Message);
                return string.Empty;
            }
        }
    }

    private static Rectangle RelativeRegion(
        Bitmap bitmap,
        double left,
        double top,
        double right,
        double bottom)
    {
        var x0 = (int)Math.Floor(Math.Clamp(left, 0, 1) * bitmap.Width);
        var y0 = (int)Math.Floor(Math.Clamp(top, 0, 1) * bitmap.Height);
        var x1 = (int)Math.Ceiling(Math.Clamp(right, 0, 1) * bitmap.Width);
        var y1 = (int)Math.Ceiling(Math.Clamp(bottom, 0, 1) * bitmap.Height);
        if (x1 <= x0 || y1 <= y0)
        {
            return Rectangle.Empty;
        }

        return Rectangle.FromLTRB(
            Math.Clamp(x0, 0, bitmap.Width),
            Math.Clamp(y0, 0, bitmap.Height),
            Math.Clamp(x1, 0, bitmap.Width),
            Math.Clamp(y1, 0, bitmap.Height));
    }

    private static Bitmap PreprocessRegion(
        Bitmap source,
        Rectangle region,
        double scale,
        bool grayAutocontrast,
        int? threshold)
    {
        var width = Math.Max(1, (int)Math.Round(region.Width * scale));
        var height = Math.Max(1, (int)Math.Round(region.Height * scale));
        Bitmap? grayscale = null;
        Bitmap? resized = null;
        try
        {
            Bitmap input;
            if (grayAutocontrast)
            {
                grayscale = GrayscaleAutocontrast(source, region);
                input = grayscale;
            }
            else
            {
                input = source;
            }

            resized = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (var graphics = Graphics.FromImage(resized))
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                if (grayAutocontrast)
                {
                    graphics.DrawImage(
                        input,
                        new Rectangle(0, 0, width, height),
                        0,
                        0,
                        region.Width,
                        region.Height,
                        GraphicsUnit.Pixel);
                }
                else
                {
                    graphics.DrawImage(
                        input,
                        new Rectangle(0, 0, width, height),
                        region.X,
                        region.Y,
                        region.Width,
                        region.Height,
                        GraphicsUnit.Pixel);
                }
            }

            if (threshold is null)
            {
                var withoutThreshold = resized;
                resized = null;
                return withoutThreshold;
            }

            var result = resized;
            resized = null;
            ApplyThreshold(result, threshold.Value);
            return result;
        }
        finally
        {
            grayscale?.Dispose();
            resized?.Dispose();
        }
    }

    private static Bitmap GrayscaleAutocontrast(Bitmap source, Rectangle region)
    {
        var width = region.Width;
        var height = region.Height;
        var output = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        var sourceData = source.LockBits(
            new Rectangle(0, 0, source.Width, source.Height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        var outputData = output.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format24bppRgb);
        try
        {
            var sourceStride = Math.Abs(sourceData.Stride);
            var sourceBytes = new byte[sourceStride * source.Height];
            Marshal.Copy(sourceData.Scan0, sourceBytes, 0, sourceBytes.Length);
            var luminance = new byte[width * height];
            var minimum = 255;
            var maximum = 0;
            for (var y = 0; y < height; y++)
            {
                var sourceRow = (region.Y + y) * sourceStride;
                for (var x = 0; x < width; x++)
                {
                    var index = sourceRow + (region.X + x) * 4;
                    var blue = sourceBytes[index];
                    var green = sourceBytes[index + 1];
                    var red = sourceBytes[index + 2];
                    var value = (byte)((red * 299 + green * 587 + blue * 114) / 1000);
                    luminance[y * width + x] = value;
                    minimum = Math.Min(minimum, value);
                    maximum = Math.Max(maximum, value);
                }
            }

            var outputStride = Math.Abs(outputData.Stride);
            var outputBytes = new byte[outputStride * height];
            var range = maximum - minimum;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var value = luminance[y * width + x];
                    var mapped = range > 0
                        ? (byte)((value - minimum) * 255 / range)
                        : value;
                    var index = y * outputStride + x * 3;
                    outputBytes[index] = mapped;
                    outputBytes[index + 1] = mapped;
                    outputBytes[index + 2] = mapped;
                }
            }

            Marshal.Copy(outputBytes, 0, outputData.Scan0, outputBytes.Length);
        }
        finally
        {
            output.UnlockBits(outputData);
            source.UnlockBits(sourceData);
        }

        return output;
    }

    private static void ApplyThreshold(Bitmap bitmap, int threshold)
    {
        var data = bitmap.LockBits(
            new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadWrite,
            PixelFormat.Format24bppRgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            var bytes = new byte[stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            for (var y = 0; y < bitmap.Height; y++)
            {
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var index = y * stride + x * 3;
                    var value = (bytes[index] + bytes[index + 1] + bytes[index + 2]) / 3;
                    var mapped = value > threshold ? (byte)255 : (byte)0;
                    bytes[index] = mapped;
                    bytes[index + 1] = mapped;
                    bytes[index + 2] = mapped;
                }
            }

            Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static string BuildDiagnostics(string screenText, string titleText, string tooltipText)
    {
        var builder = new StringBuilder();
        builder.AppendLine("=== screen ===").AppendLine(screenText);
        if (!string.IsNullOrWhiteSpace(titleText))
        {
            builder.AppendLine("=== title ===").AppendLine(titleText);
        }

        if (!string.IsNullOrWhiteSpace(tooltipText))
        {
            builder.AppendLine("=== tooltip ===").AppendLine(tooltipText);
        }

        return builder.ToString();
    }

    private bool MovePointerForHover(int screenX, int screenY)
    {
        EnsureDpiAwareness();
        var left = GetSystemMetrics(SystemMetricsVirtualScreenX);
        var top = GetSystemMetrics(SystemMetricsVirtualScreenY);
        var width = GetSystemMetrics(SystemMetricsVirtualScreenWidth);
        var height = GetSystemMetrics(SystemMetricsVirtualScreenHeight);
        if (width <= 1 || height <= 1)
        {
            return false;
        }

        var normalizedX = (int)Math.Round((screenX - left) * 65535.0 / (width - 1));
        var normalizedY = (int)Math.Round((screenY - top) * 65535.0 / (height - 1));
        var input = new INPUT
        {
            Type = InputTypeMouse,
            Union = new InputUnion
            {
                Mouse = new MOUSEINPUT
                {
                    Dx = normalizedX,
                    Dy = normalizedY,
                    DwFlags = MouseEventMove | MouseEventAbsolute | MouseEventVirtualDesk,
                },
            },
        };
        var inputs = new[] { input };
        return SendInput(1, inputs, Marshal.SizeOf<INPUT>()) == 1;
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
            var requiredPixels = Math.Max(
                60,
                Math.Min(_options.PurpleMinPixelCount, bitmap.Width * bitmap.Height / 10_000));
            var regionWidth = x1 - x0;
            var regionHeight = y1 - y0;
            if (regionWidth <= 0 || regionHeight <= 0)
            {
                return new PurpleDetection(false, null);
            }

            var mask = new bool[regionWidth * regionHeight];
            var totalPixels = 0;
            for (var y = y0; y < y1; y++)
            {
                var row = y * stride;
                var maskRow = (y - y0) * regionWidth;
                for (var x = x0; x < x1; x++)
                {
                    var index = row + x * 4;
                    var blue = bytes[index];
                    var green = bytes[index + 1];
                    var red = bytes[index + 2];
                    if (blue < _options.PurpleMinBlue ||
                        red < _options.PurpleMinRed ||
                        green < _options.PurpleMinGreen ||
                        red > _options.PurpleMaxRed ||
                        green > _options.PurpleMaxGreen ||
                        blue - red < _options.PurpleMinBlueMinusRed)
                    {
                        continue;
                    }

                    var safeGreen = Math.Max((int)green, 1);
                    var blueOverGreen = blue / (double)safeGreen;
                    var redOverGreen = red / (double)safeGreen;
                    if (blueOverGreen < _options.PurpleBlueOverGreen ||
                        blueOverGreen > _options.PurpleMaxBlueOverGreen ||
                        redOverGreen < _options.PurpleRedOverGreen ||
                        redOverGreen > _options.PurpleMaxRedOverGreen)
                    {
                        continue;
                    }

                    mask[maskRow + (x - x0)] = true;
                    totalPixels++;
                }
            }

            if (totalPixels < requiredPixels)
            {
                return new PurpleDetection(false, null);
            }

            PurpleComponent? best = null;
            var queue = new Queue<int>();
            for (var start = 0; start < mask.Length; start++)
            {
                if (!mask[start])
                {
                    continue;
                }

                mask[start] = false;
                queue.Enqueue(start);
                var count = 0;
                var minX = regionWidth;
                var minY = regionHeight;
                var maxX = -1;
                var maxY = -1;
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    var localY = current / regionWidth;
                    var localX = current % regionWidth;
                    count++;
                    minX = Math.Min(minX, localX);
                    minY = Math.Min(minY, localY);
                    maxX = Math.Max(maxX, localX);
                    maxY = Math.Max(maxY, localY);

                    for (var dy = -1; dy <= 1; dy++)
                    {
                        var neighbourY = localY + dy;
                        if (neighbourY < 0 || neighbourY >= regionHeight)
                        {
                            continue;
                        }

                        for (var dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0)
                            {
                                continue;
                            }

                            var neighbourX = localX + dx;
                            if (neighbourX < 0 || neighbourX >= regionWidth)
                            {
                                continue;
                            }

                            var neighbour = neighbourY * regionWidth + neighbourX;
                            if (!mask[neighbour])
                            {
                                continue;
                            }

                            mask[neighbour] = false;
                            queue.Enqueue(neighbour);
                        }
                    }
                }

                if (best is null || count > best.Value.PixelCount)
                {
                    best = new PurpleComponent(
                        count,
                        Rectangle.FromLTRB(
                            x0 + minX,
                            y0 + minY,
                            x0 + maxX + 1,
                            y0 + maxY + 1));
                }
            }

            if (best is null || best.Value.PixelCount < requiredPixels)
            {
                return new PurpleDetection(false, null);
            }

            return new PurpleDetection(
                true,
                best.Value.Region);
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

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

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

    private readonly record struct PurpleComponent(int PixelCount, Rectangle Region);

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

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint DwFlags;
        public uint Time;
        public nint DwExtraInfo;
    }

    private const uint InputTypeMouse = 0;
    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventAbsolute = 0x8000;
    private const uint MouseEventVirtualDesk = 0x4000;
    private const int SystemMetricsVirtualScreenX = 76;
    private const int SystemMetricsVirtualScreenY = 77;
    private const int SystemMetricsVirtualScreenWidth = 78;
    private const int SystemMetricsVirtualScreenHeight = 79;
}
