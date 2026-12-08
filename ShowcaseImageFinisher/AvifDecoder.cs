using System.Diagnostics;
using System.IO;

namespace ShowcaseImageFinisher;

/// <summary>
/// AVIF decoding via the official <c>avifdec.exe</c> (libavif, static
/// build) placed next to this app's exe — the mirror of
/// <see cref="AvifEncoder"/> for the input side.
///
/// Why an external exe: the shipped SkiaSharp build has no AVIF
/// decoder, so AVIF files (e.g. product photos a browser saved from
/// a shop CDN with a .jpg name) cannot be read at all without help.
/// avifdec converts them to a temporary PNG, which SkiaSharp then
/// decodes as usual. The temp folder is always removed afterwards.
/// </summary>
public static class AvifDecoder
{
    public static string? DecoderPath { get; } = FindDecoder();

    public static bool IsAvailable => DecoderPath is not null;

    private static string? FindDecoder()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "avifdec.exe");
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Decodes AVIF bytes to PNG bytes via avifdec.exe. Throws with a
    /// guidance message when avifdec.exe is missing or fails.
    /// </summary>
    public static byte[] DecodeToPngBytes(byte[] avifBytes)
    {
        var exe = DecoderPath ?? throw new InvalidDataException(
            "このファイルは AVIF 形式です。入力するには avifdec.exe が必要です" +
            "（libavif 公式リリースの avifdec.exe を exe と同じフォルダに置いてください）");

        var dir = Path.Combine(Path.GetTempPath(), "ShowcaseImageFinisher",
            "avifdec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var inPath = Path.Combine(dir, "in.avif");
            var outPath = Path.Combine(dir, "out.png");
            File.WriteAllBytes(inPath, avifBytes);

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add(inPath);
            psi.ArgumentList.Add(outPath);

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("avifdec.exe を起動できませんでした");
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            proc.WaitForExit();
            if (proc.ExitCode != 0 || !File.Exists(outPath))
            {
                var detail = FirstLine(stderr.Result) ?? FirstLine(stdout.Result)
                    ?? $"終了コード {proc.ExitCode}";
                throw new InvalidDataException($"AVIF の読み込みに失敗しました: {detail}");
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
}
