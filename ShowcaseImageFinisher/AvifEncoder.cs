using System.Diagnostics;
using System.IO;
using SkiaSharp;

namespace ShowcaseImageFinisher;

/// <summary>
/// AVIF encoding via the official <c>avifenc.exe</c> (libavif, static
/// build) placed next to this app's exe.
///
/// Why an external exe: SkiaSharp lists AVIF among its encode formats
/// but its shipped builds contain no AVIF encoder (Encode returns
/// false — verified), and the MSYS2 libavif DLL pulls in roughly ten
/// dependency DLLs (aom, dav1d, rav1e, SVT-AV1, libyuv, ...). The
/// official libavif release ships avifenc as one self-contained exe,
/// which keeps the "loose component next to the exe" pattern used for
/// libjxl and libimagequant.
///
/// The cutout is handed over as a temporary lossless PNG (pixels only,
/// so no metadata can leak into the AVIF) and the temp folder is
/// always removed afterwards.
/// </summary>
public static class AvifEncoder
{
    /// <summary>Color/alpha quality used in size-priority mode,
    /// matching the WebP lossy quality of 90.</summary>
    public const int LossyQuality = 90;

    public static string? EncoderPath { get; } = FindEncoder();

    public static bool IsAvailable => EncoderPath is not null;

    private static string? FindEncoder()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "avifenc.exe");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Human-readable diagnosis of the avifenc.exe situation.</summary>
    public static string Diagnose() => IsAvailable
        ? "利用できます（avifenc.exe）"
        : "avifenc.exe が exe のフォルダにありません";

    /// <summary>
    /// Encodes RGBA as AVIF: mathematically lossless with
    /// <paramref name="lossless"/> set, quality 90 (color and alpha)
    /// otherwise. Throws with a guidance message when avifenc.exe is
    /// missing or fails.
    /// </summary>
    public static byte[] EncodeRgba(byte[] rgba, int w, int h, bool lossless)
    {
        var exe = EncoderPath ?? throw new InvalidOperationException(
            "avifenc.exe が見つかりません。libavif 公式リリースの avifenc.exe を exe と同じフォルダに置いてください");

        var dir = Path.Combine(Path.GetTempPath(), "ShowcaseImageFinisher",
            "avif-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var inPath = Path.Combine(dir, "in.png");
            var outPath = Path.Combine(dir, "out.avif");
            File.WriteAllBytes(inPath, EncodeTempPng(rgba, w, h));

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            if (lossless)
            {
                psi.ArgumentList.Add("--lossless");
            }
            else
            {
                psi.ArgumentList.Add("-q");
                psi.ArgumentList.Add(LossyQuality.ToString());
                psi.ArgumentList.Add("--qalpha");
                psi.ArgumentList.Add(LossyQuality.ToString());
            }
            psi.ArgumentList.Add(inPath);
            psi.ArgumentList.Add(outPath);

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("avifenc.exe を起動できませんでした");
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            proc.WaitForExit();
            if (proc.ExitCode != 0 || !File.Exists(outPath))
            {
                var detail = FirstLine(stderr.Result) ?? FirstLine(stdout.Result)
                    ?? $"終了コード {proc.ExitCode}";
                throw new InvalidOperationException($"AVIF エンコードに失敗しました: {detail}");
            }
            return File.ReadAllBytes(outPath);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
        }
    }

    private static string? FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = text.Trim().Split('\n')[0].Trim();
        return line.Length == 0 ? null : line;
    }

    /// <summary>Lossless PNG of the raw pixels, used only as the
    /// hand-off format to avifenc (it carries no metadata).</summary>
    private static byte[] EncodeTempPng(byte[] rgba, int w, int h)
    {
        using var bmp = new SKBitmap();
        unsafe
        {
            fixed (byte* p = rgba)
                if (!bmp.InstallPixels(
                        new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul),
                        (IntPtr)p, w * 4))
                    throw new InvalidOperationException("画像バッファの取り込みに失敗しました");
        }
        using var pixmap = bmp.PeekPixels()
            ?? throw new InvalidOperationException("画像ピクセルの取得に失敗しました");
        using var ms = new MemoryStream();
        if (!pixmap.Encode(ms, SKEncodedImageFormat.Png, 100))
            throw new InvalidOperationException("一時PNGの作成に失敗しました");
        return ms.ToArray();
    }
}
