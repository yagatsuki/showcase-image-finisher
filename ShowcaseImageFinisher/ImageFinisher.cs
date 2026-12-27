using System.IO;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace ShowcaseImageFinisher;

public enum OutputFormat { Png, Webp, JpegXl, Avif }

public static class OutputFormatInfo
{
    public static string Extension(this OutputFormat f) => f switch
    {
        OutputFormat.Png => ".png",
        OutputFormat.Webp => ".webp",
        OutputFormat.JpegXl => ".jxl",
        OutputFormat.Avif => ".avif",
        _ => ".png",
    };
}

/// <summary>Optional finishing touches applied while composing.</summary>
public sealed record FinishOptions
{
    /// <summary>Pull semi-transparent edge colors toward the subject
    /// color, removing the background-colored halo around the outline.</summary>
    public bool Defringe { get; init; }

    /// <summary>Trim to the largest connected subject only, ignoring
    /// other objects (logos, badges) that survived removal.</summary>
    public bool LargestSubjectOnly { get; init; }

    /// <summary>Transparent margin kept around the subject, in pixels.
    /// Used for every side that has no per-side value below.</summary>
    public int Padding { get; init; }

    /// <summary>Per-side margins (top / bottom / left / right).
    /// A null side falls back to <see cref="Padding"/>.</summary>
    public int? PaddingTop { get; init; }
    public int? PaddingBottom { get; init; }
    public int? PaddingLeft { get; init; }
    public int? PaddingRight { get; init; }

    /// <summary>Aspect ratio to expand the trimmed box to, as width :
    /// height units (e.g. 16 : 9). 0 disables. The box only grows,
    /// centred on the subject; area outside the source image is filled
    /// with transparency.</summary>
    public int AspectW { get; init; }
    public int AspectH { get; init; }

    /// <summary>Mirror the finished image horizontally, applied last
    /// (after trimming, padding and the aspect expansion).</summary>
    public bool FlipHorizontal { get; init; }

    /// <summary>Keep only the nearest subject, judged by estimated
    /// depth (Depth Anything V2). For photos where the remover merged
    /// the subject with artwork printed on a flat backdrop behind it
    /// (e.g. a product box): the print sits at the backdrop's depth
    /// and is cut from the mask, while the subject in front survives
    /// whole. Needs the depth model path in ProcessFile.</summary>
    public bool NearestSubjectOnly { get; init; }

    /// <summary>How far below the Otsu core threshold the depth cut
    /// still keeps mask pixels connected to the core (0 to 0.30).
    /// Smaller cuts backdrop print harder but risks the subject's far
    /// parts; larger plays safe. 0.14 is the long-standing default,
    /// tuned on the printed-box case.</summary>
    public float DepthBand { get; init; } = 0.14f;

    /// <summary>Repair interior transparent holes (windows or plates
    /// judged as background) with a second removal pass: when the mask
    /// encloses at least 200 transparent pixels, everything outside
    /// the outer contour is painted magenta and removal runs again on
    /// the painted image; only the contour interior takes the second
    /// mask, so the outer outline and fringe stay from the first pass.
    /// Images without such holes cost one hole check and nothing else.
    /// Applied after the depth cut, so painted-over backdrop print
    /// cannot come back. On by default.</summary>
    public bool TwoPass { get; init; } = true;

    /// <summary>Tighten large semi-transparent interior regions to
    /// opaque. A white body or plate can come out half-transparent
    /// (alpha around 200) without any fully transparent hole, so the
    /// two-pass repair never triggers; this guard measures the
    /// largest semi-transparent component (alpha 9..230) at least
    /// 3 px inside the filled outer contour and, at 1,100 px or
    /// more, sets that component's alpha to 255 over the original
    /// pixels. Truly transparent interior (between spokes, under a
    /// wing) and small semi-transparent parts (glass, edges) are
    /// left alone. On by default. Does not run for u2netp: its
    /// masks are soft enough that normal images carry large
    /// semi-transparent interior regions (measured up to ~2,900 px,
    /// overlapping the defect range), so no threshold separates
    /// defects from normal softness there.</summary>
    public bool AlphaGuard { get; init; } = true;

    /// <summary>Size-first (lossy) encoding instead of lossless:
    /// PNG is quantized to a 256-color palette,
    /// WebP uses lossy quality 90, JPEG XL uses distance 1.0,
    /// AVIF uses quality 90 for color and alpha.</summary>
    public bool SizePriority { get; init; }

    public static readonly FinishOptions Default = new();
}

/// <summary>
/// Decode (many formats via SkiaSharp), compose the cutout, trim the
/// transparent margins, and encode (PNG / WebP / JPEG XL / AVIF,
/// losslessly by default or size-first in SizePriority mode).
/// The trim matches the trim-transparent-pixels tool: pixels with
/// alpha &lt;= threshold (default 8) count as transparent, which removes
/// the near-zero alpha noise background removal leaves behind.
/// </summary>
public static class ImageFinisher
{
    /// <summary>Decodes image bytes to unpremultiplied RGBA (w*h*4).</summary>
    public static (byte[] Rgba, int W, int H) DecodeRgba(byte[] bytes)
    {
        var bmp = TryDecode(bytes);
        if (bmp is null && SniffImageFormat(bytes) == "AVIF")
        {
            // No SkiaSharp decoder for AVIF; avifdec.exe (when placed
            // next to the exe) converts it to PNG first. Its guidance
            // exception propagates when the exe is missing.
            bmp = TryDecode(AvifDecoder.DecodeToPngBytes(bytes));
        }
        using var decoded = bmp ?? throw UndecodableError(bytes);
        var (w, h) = (decoded.Width, decoded.Height);
        using var rgba = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(rgba))
            canvas.DrawBitmap(decoded, 0, 0);
        var buf = new byte[w * h * 4];
        Marshal.Copy(rgba.GetPixels(), buf, 0, buf.Length);
        return (buf, w, h);
    }

    private static SKBitmap? TryDecode(byte[] bytes)
    {
        // SKBitmap.Decode(byte[]) throws ArgumentNullException when no
        // codec exists for the data (the shipped SkiaSharp build has no
        // AVIF / HEIC / JPEG XL decoder).
        try { return SKBitmap.Decode(bytes); }
        catch (ArgumentNullException) { return null; }
    }

    private static InvalidDataException UndecodableError(byte[] bytes) =>
        SniffImageFormat(bytes) switch
        {
            "HEIC" => new InvalidDataException(
                "このファイルは HEIC 形式のようです。SIF は HEIC の入力に対応していません"),
            "JPEG XL" => new InvalidDataException(
                "このファイルは JPEG XL 形式のようです。SIF は JPEG XL の入力に対応していません"),
            { } name => new InvalidDataException(
                $"このファイルは {name} 形式のようですが、読み込めませんでした（ファイルが壊れている可能性があります）"),
            _ => new InvalidDataException(
                "対応していない画像形式、または壊れたファイルです"),
        };

    /// <summary>
    /// Best-effort format detection from magic bytes, used only to
    /// make "cannot read this file" errors specific (the extension
    /// cannot be trusted: browsers save AVIF bytes under .jpg names).
    /// Returns null when nothing matches.
    /// </summary>
    private static string? SniffImageFormat(byte[] b)
    {
        static bool At(byte[] b, int off, string s)
        {
            if (b.Length < off + s.Length) return false;
            for (var i = 0; i < s.Length; i++)
                if (b[off + i] != (byte)s[i]) return false;
            return true;
        }

        if (b.Length >= 4 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
            return "PNG";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return "JPEG";
        if (At(b, 0, "GIF8")) return "GIF";
        if (At(b, 0, "RIFF") && At(b, 8, "WEBP")) return "WebP";
        if (At(b, 0, "BM")) return "BMP";
        if (b.Length >= 4 &&
            ((b[0] == 0x49 && b[1] == 0x49 && b[2] == 0x2A && b[3] == 0x00) ||
             (b[0] == 0x4D && b[1] == 0x4D && b[2] == 0x00 && b[3] == 0x2A)))
            return "TIFF";
        if (b.Length >= 4 && b[0] == 0x00 && b[1] == 0x00 && b[2] == 0x01 && b[3] == 0x00)
            return "ICO";
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0x0A)
            return "JPEG XL";
        if (At(b, 4, "ftyp") && b.Length >= 12)
        {
            var brand = System.Text.Encoding.ASCII.GetString(b, 8, 4);
            return brand switch
            {
                "avif" or "avis" => "AVIF",
                "heic" or "heix" or "hevc" or "mif1" or "mif2" or "msf1" => "HEIC",
                "jxl " => "JPEG XL",
                _ => null,
            };
        }
        return null;
    }

    /// <summary>Flattens RGBA onto black and returns RGB triplets (w*h*3).</summary>
    public static byte[] FlattenRgb(byte[] rgba, int w, int h)
    {
        using var src = new SKBitmap();
        unsafe
        {
            fixed (byte* p = rgba)
                if (!src.InstallPixels(
                        new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul),
                        (IntPtr)p, w * 4))
                    throw new InvalidOperationException("画像バッファの取り込みに失敗しました");
        }
        using var flat = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgb888x, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.Black);
            canvas.DrawBitmap(src, 0, 0);
        }
        var px = new byte[w * h * 4];
        Marshal.Copy(flat.GetPixels(), px, 0, px.Length);
        var rgb = new byte[w * h * 3];
        for (int i = 0, j = 0; i < px.Length; i += 4, j += 3)
        {
            rgb[j] = px[i]; rgb[j + 1] = px[i + 1]; rgb[j + 2] = px[i + 2];
        }
        return rgb;
    }

    /// <summary>
    /// Applies the mask as the new alpha (multiplied by any existing
    /// alpha), cleans near-zero alpha noise, and trims to the content.
    /// </summary>
    public static (byte[] Rgba, int W, int H) ComposeAndTrim(
        byte[] rgba, int w, int h, byte[] mask, int threshold = 8,
        FinishOptions? options = null)
    {
        options ??= FinishOptions.Default;
        var a = (byte[])rgba.Clone();
        for (var i = 0; i < w * h; i++)
        {
            var alpha = mask[i] * a[i * 4 + 3] / 255;
            a[i * 4 + 3] = (byte)(alpha <= threshold ? 0 : alpha);
        }
        if (options.Defringe) DefringeEdges(a, w, h);
        // The bounding box counts only majority-opaque pixels as content.
        // Background removers leave faint residue (alpha up to ~60) where
        // other objects used to be (logos, badges); counting it would hold
        // the box open to the image edge even though nothing is visible.
        const int contentThreshold = 128;
        var (minX, minY, maxX, maxY) = (w, h, -1, -1);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (a[(y * w + x) * 4 + 3] <= contentThreshold) continue;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        if (maxX < 0) throw new InvalidDataException("背景除去の結果、画像全体が透明になりました");
        if (options.LargestSubjectOnly)
            (minX, minY, maxX, maxY) = LargestComponentBox(a, w, h, contentThreshold);
        {
            var padL = options.PaddingLeft ?? options.Padding;
            var padR = options.PaddingRight ?? options.Padding;
            var padT = options.PaddingTop ?? options.Padding;
            var padB = options.PaddingBottom ?? options.Padding;
            if (padL > 0) minX = Math.Max(0, minX - padL);
            if (padR > 0) maxX = Math.Min(w - 1, maxX + padR);
            if (padT > 0) minY = Math.Max(0, minY - padT);
            if (padB > 0) maxY = Math.Min(h - 1, maxY + padB);
        }
        if (options.AspectW > 0 && options.AspectH > 0)
        {
            var boxW = maxX - minX + 1;
            var boxH = maxY - minY + 1;
            var k = Math.Max(
                (boxW + options.AspectW - 1) / options.AspectW,
                (boxH + options.AspectH - 1) / options.AspectH);
            var targetW = options.AspectW * k;
            var targetH = options.AspectH * k;
            // Expand around the box centre. The box may leave the image;
            // the extraction below fills the outside with transparency.
            minX = (int)Math.Round(minX + boxW / 2.0 - targetW / 2.0);
            minY = (int)Math.Round(minY + boxH / 2.0 - targetH / 2.0);
            maxX = minX + targetW - 1;
            maxY = minY + targetH - 1;
        }
        var (nw, nh) = (maxX - minX + 1, maxY - minY + 1);
        byte[] result;
        if (nw == w && nh == h && minX == 0 && minY == 0)
        {
            result = a;
        }
        else
        {
            result = new byte[nw * nh * 4];
            for (var y = 0; y < nh; y++)
            {
                var sy = minY + y;
                if (sy < 0 || sy >= h) continue; // transparent extension
                var sxFrom = Math.Max(0, minX);
                var sxTo = Math.Min(w - 1, maxX);
                if (sxTo < sxFrom) continue;
                Buffer.BlockCopy(a, (sy * w + sxFrom) * 4, result,
                    (y * nw + (sxFrom - minX)) * 4, (sxTo - sxFrom + 1) * 4);
            }
        }
        if (options.FlipHorizontal) FlipRows(result, nw, nh);
        return (result, nw, nh);
    }

    /// <summary>Mirrors an RGBA buffer horizontally, in place.</summary>
    private static void FlipRows(byte[] rgba, int w, int h)
    {
        var row = new byte[w * 4];
        for (var y = 0; y < h; y++)
        {
            var off = y * w * 4;
            for (var x = 0; x < w; x++)
                Buffer.BlockCopy(rgba, off + x * 4, row, (w - 1 - x) * 4, 4);
            Buffer.BlockCopy(row, 0, rgba, off, w * 4);
        }
    }

    private static readonly (int Dx, int Dy)[] Neighbors = { (-1, 0), (1, 0), (0, -1), (0, 1) };

    /// <summary>
    /// Decontaminates semi-transparent edge pixels: their color is pulled
    /// toward the nearest opaque neighbor (the subject's own color), which
    /// removes the halo of background color around the outline.
    /// </summary>
    private static void DefringeEdges(byte[] a, int w, int h)
    {
        var src = (byte[])a.Clone();
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = (y * w + x) * 4;
            var alpha = src[i + 3];
            if (alpha == 0 || alpha == 255) continue;
            foreach (var (dx, dy) in Neighbors)
            {
                var nx = x + dx; var ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                var j = (ny * w + nx) * 4;
                if (src[j + 3] < 250) continue;
                a[i] = (byte)(src[i] * 0.35 + src[j] * 0.65);
                a[i + 1] = (byte)(src[i + 1] * 0.35 + src[j + 1] * 0.65);
                a[i + 2] = (byte)(src[i + 2] * 0.35 + src[j + 2] * 0.65);
                break;
            }
        }
    }

    /// <summary>
    /// Bounding box of the largest connected component of content pixels
    /// (union-find labeling, then per-component statistics).
    /// </summary>
    private static (int MinX, int MinY, int MaxX, int MaxY) LargestComponentBox(
        byte[] a, int w, int h, int contentThreshold)
    {
        var labels = new int[w * h];
        var parent = new List<int> { 0 };
        int Find(int v)
        {
            while (parent[v] != v) { parent[v] = parent[parent[v]]; v = parent[v]; }
            return v;
        }
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var idx = y * w + x;
            if (a[idx * 4 + 3] <= contentThreshold) continue;
            var left = x > 0 ? labels[idx - 1] : 0;
            var top = y > 0 ? labels[idx - w] : 0;
            if (left == 0 && top == 0)
            {
                labels[idx] = parent.Count;
                parent.Add(parent.Count);
            }
            else if (left != 0 && top != 0)
            {
                var rl = Find(left); var rt = Find(top);
                if (rl != rt) parent[Math.Max(rl, rt)] = Math.Min(rl, rt);
                labels[idx] = Math.Min(rl, rt);
            }
            else labels[idx] = left != 0 ? left : top;
        }
        var stats = new Dictionary<int, (int Count, int MinX, int MinY, int MaxX, int MaxY)>();
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var l = labels[y * w + x];
            if (l == 0) continue;
            var r = Find(l);
            if (!stats.TryGetValue(r, out var s)) s = (0, w, h, -1, -1);
            s.Count++;
            if (x < s.MinX) s.MinX = x;
            if (x > s.MaxX) s.MaxX = x;
            if (y < s.MinY) s.MinY = y;
            if (y > s.MaxY) s.MaxY = y;
            stats[r] = s;
        }
        var best = stats.Values.MaxBy(s => s.Count);
        return (best.MinX, best.MinY, best.MaxX, best.MaxY);
    }

    /// <summary>Lossy WebP quality used in size-priority mode.</summary>
    public const float WebpLossyQuality = 90f;

    /// <summary>Encodes trimmed RGBA in the chosen format, losslessly
    /// by default or size-first when <see cref="FinishOptions.SizePriority"/>
    /// is set.</summary>
    public static byte[] Encode(byte[] rgba, int w, int h, OutputFormat format,
        FinishOptions? options = null)
    {
        var sizePriority = options?.SizePriority == true;
        if (format == OutputFormat.Png && sizePriority)
        {
            // Prefer libimagequant (higher quality) when its DLL
            // sits next to the exe; any failure falls back to the
            // built-in quantizer so the batch never breaks over it.
            // Parameters measured on real background-removed cutouts:
            // the palette cap is 192, not 256 (at 256 the dithered
            // indices compress slightly worse than the built-in
            // output; at 192 it is smaller and lower-error), and the
            // dithering level is 0.5, which shrank files a further
            // 3-7% at unchanged error (full dithering is index noise
            // that deflate cannot match).
            if (ImageQuantizer.IsAvailable)
            {
                try
                {
                    return ImageQuantizer.EncodeQuantizedPng(rgba, w, h,
                        maxColors: 192, ditheringLevel: 0.5f);
                }
                catch { /* fall through to the built-in quantizer */ }
            }
            return PngQuantizer.EncodeQuantizedPng(rgba, w, h);
        }
        if (format == OutputFormat.JpegXl)
            return JxlEncoder.EncodeRgba(rgba, w, h, lossless: !sizePriority);
        if (format == OutputFormat.Avif)
            return AvifEncoder.EncodeRgba(rgba, w, h, lossless: !sizePriority);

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
        var ok = format == OutputFormat.Webp
            ? pixmap.Encode(ms, sizePriority
                ? new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, WebpLossyQuality)
                : new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 100))
            : pixmap.Encode(ms, SKEncodedImageFormat.Png, 100);
        if (!ok) throw new InvalidOperationException("画像のエンコードに失敗しました");
        return ms.ToArray();
    }

    /// <summary>Full pipeline for one file. Returns output size info,
    /// the interior-hole pixel count the two-pass repair fixed and
    /// the semi-transparent pixel count the alpha guard tightened
    /// (0 when each did not run).</summary>
    public static (int W, int H, long Bytes, int TwoPassHoles, int AlphaGuardPx) ProcessFile(
        string inputPath, string outputPath, ModelDef def, string modelPath,
        OutputFormat format, FinishOptions? options = null,
        string? depthModelPath = null)
    {
        var bytes = File.ReadAllBytes(inputPath);
        var (rgba, w, h) = DecodeRgba(bytes);
        var flat = FlattenRgb(rgba, w, h);
        var mask = BgRemover.PredictMask(def, modelPath, flat, w, h);
        if (options?.NearestSubjectOnly == true && depthModelPath is not null)
        {
            var depth = DepthEstimator.PredictDepth(depthModelPath, flat, w, h);
            CutMaskByDepth(mask, depth, w, h, options.DepthBand);
        }
        var twoPassHoles = 0;
        if (options?.TwoPass != false)
            twoPassHoles = RepairInteriorHoles(def, modelPath, flat, mask, w, h);
        var alphaGuardPx = 0;
        if (options?.AlphaGuard != false && def.Id != "u2netp")
            alphaGuardPx = TightenSemiTransparentInterior(mask, w, h);
        var (cut, cw, ch) = ComposeAndTrim(rgba, w, h, mask, 8, options);
        var encoded = Encode(cut, cw, ch, format, options);
        File.WriteAllBytes(outputPath, encoded);
        return (cw, ch, encoded.LongLength, twoPassHoles, alphaGuardPx);
    }

    /// <summary>
    /// Second removal pass for interior transparent holes, in place.
    /// Windows and white plates can match the background closely
    /// enough that the remover judges them as background, leaving a
    /// transparent hole inside the subject. When the mask encloses
    /// at least 200 transparent pixels, everything outside the outer
    /// contour is painted magenta (a color the subject does not
    /// contain) and removal runs again on the painted image: the
    /// interior is then judged against an unrelated color instead of
    /// the background it resembles. Only the contour interior takes
    /// the second mask; the outer outline and fringe stay exactly as
    /// the first pass made them. Returns the hole pixel count that
    /// triggered the second pass, or 0 when it did not run.
    /// Verified on a black RX-8 whose rear plate vanished (holes
    /// 959 and 2,379 px, both to 0, content unchanged) and on the
    /// printed-box case with the depth cut (no holes, no trigger).
    /// </summary>
    private static int RepairInteriorHoles(
        ModelDef def, string modelPath, byte[] flatRgb, byte[] mask, int w, int h)
    {
        const int contentThreshold = 128;
        const int visibleThreshold = 8;
        const int holeMinimum = 200;
        var filled = FillHoles(mask, w, h, contentThreshold);
        var holePx = 0;
        for (var i = 0; i < w * h; i++)
            if (filled[i] && mask[i] <= visibleThreshold) holePx++;
        if (holePx < holeMinimum) return 0;

        // Paint only outside the contour, keeping a 2 px ring of
        // original pixels so thin edge parts the first pass caught
        // faintly are not painted over.
        var keepOriginal = filled;
        for (var pass = 0; pass < 2; pass++)
        {
            var grown = (bool[])keepOriginal.Clone();
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var idx = y * w + x;
                if (keepOriginal[idx]) continue;
                if ((x > 0 && keepOriginal[idx - 1]) || (x < w - 1 && keepOriginal[idx + 1]) ||
                    (y > 0 && keepOriginal[idx - w]) || (y < h - 1 && keepOriginal[idx + w]))
                    grown[idx] = true;
            }
            keepOriginal = grown;
        }
        var painted = (byte[])flatRgb.Clone();
        for (var i = 0; i < w * h; i++)
        {
            if (keepOriginal[i]) continue;
            painted[i * 3] = 255;
            painted[i * 3 + 1] = 0;
            painted[i * 3 + 2] = 255;
        }
        var mask2 = BgRemover.PredictMask(def, modelPath, painted, w, h);
        for (var i = 0; i < w * h; i++)
            if (filled[i]) mask[i] = mask2[i];
        return holePx;
    }

    /// <summary>Content pixels (mask above the threshold) plus every
    /// region they enclose: flood the exterior in from the border
    /// over non-content, and whatever the flood cannot reach is
    /// interior.</summary>
    private static bool[] FillHoles(byte[] mask, int w, int h, int contentThreshold)
    {
        var reached = new bool[w * h];
        var stack = new Stack<int>();
        void Push(int idx)
        {
            if (!reached[idx] && mask[idx] <= contentThreshold)
            {
                reached[idx] = true;
                stack.Push(idx);
            }
        }
        for (var x = 0; x < w; x++) { Push(x); Push((h - 1) * w + x); }
        for (var y = 0; y < h; y++) { Push(y * w); Push(y * w + w - 1); }
        while (stack.Count > 0)
        {
            var idx = stack.Pop();
            var x = idx % w;
            var y = idx / w;
            if (x > 0) Push(idx - 1);
            if (x < w - 1) Push(idx + 1);
            if (y > 0) Push(idx - w);
            if (y < h - 1) Push(idx + w);
        }
        var filled = new bool[w * h];
        for (var i = 0; i < w * h; i++)
            filled[i] = !reached[i];
        return filled;
    }

    /// <summary>
    /// Alpha guard, in place: tighten large semi-transparent
    /// interior regions to opaque. The two-pass repair only fires
    /// on fully transparent holes, but a white body or plate can
    /// come out half-transparent (alpha around 200) with no hole at
    /// all. Semi-transparent pixels (alpha 9..230) at least 3 px
    /// inside the filled outer contour are labeled; any component
    /// of 1,100 px or more is a defect and its alpha becomes 255,
    /// keeping the original pixels. Truly transparent interior
    /// (between spokes, under a wing) and small semi-transparent
    /// parts (glass, edges) stay as they are, and the outline and
    /// fringe never move. Returns the tightened pixel count.
    /// Verified against the script version's measurements: the
    /// four defect cutouts of the video prototype all fired, 28
    /// normal cutouts none.
    /// </summary>
    private static int TightenSemiTransparentInterior(byte[] mask, int w, int h)
    {
        const int contentThreshold = 128;
        const int componentMinimum = 1100;
        var interior = FillHoles(mask, w, h, contentThreshold);
        for (var pass = 0; pass < 3; pass++)
        {
            var eroded = new bool[w * h];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var idx = y * w + x;
                eroded[idx] = interior[idx]
                    && x > 0 && interior[idx - 1]
                    && x < w - 1 && interior[idx + 1]
                    && y > 0 && interior[idx - w]
                    && y < h - 1 && interior[idx + w];
            }
            interior = eroded;
        }
        bool IsSemi(int idx) => interior[idx] && mask[idx] >= 9 && mask[idx] <= 230;

        // Label the semi-transparent region (union-find, same scheme
        // as CutMaskByDepth) and measure each component.
        var labels = new int[w * h];
        var parent = new List<int> { 0 };
        int Find(int v)
        {
            while (parent[v] != v) { parent[v] = parent[parent[v]]; v = parent[v]; }
            return v;
        }
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var idx = y * w + x;
            if (!IsSemi(idx)) continue;
            var left = x > 0 ? labels[idx - 1] : 0;
            var top = y > 0 ? labels[idx - w] : 0;
            if (left == 0 && top == 0)
            {
                labels[idx] = parent.Count;
                parent.Add(parent.Count);
            }
            else if (left != 0 && top != 0)
            {
                var rl = Find(left); var rt = Find(top);
                if (rl != rt) parent[Math.Max(rl, rt)] = Math.Min(rl, rt);
                labels[idx] = Math.Min(rl, rt);
            }
            else labels[idx] = left != 0 ? left : top;
        }
        var sizes = new Dictionary<int, int>();
        for (var i = 0; i < w * h; i++)
        {
            if (labels[i] == 0) continue;
            var root = Find(labels[i]);
            sizes[root] = sizes.GetValueOrDefault(root) + 1;
        }
        var tightened = 0;
        for (var i = 0; i < w * h; i++)
        {
            if (labels[i] == 0) continue;
            if (sizes[Find(labels[i])] < componentMinimum) continue;
            mask[i] = 255;
            tightened++;
        }
        return tightened;
    }

    /// <summary>
    /// Cuts the far side out of a background-removal mask, in place.
    /// Two stages, because a single depth threshold clips the far end
    /// of the subject itself (its depth grades smoothly toward the
    /// backdrop): an Otsu threshold over the depth inside the mask
    /// marks the certainly-near core, then the kept region grows to
    /// mask pixels at a lower bound (Otsu − band) that are connected
    /// to the core. A flat backdrop and anything printed on it sit at
    /// one depth and never connect to the core, so they drop out
    /// whole; the subject's far parts (a rear wheel, a wing) grade
    /// into the core and survive.
    ///
    /// The cut judges the whole visible range (mask &gt; 8, the same
    /// bound ComposeAndTrim uses), not just content pixels: the
    /// remover leaves a faint wash (mask ~10–120) over print it half
    /// recognizes, and judging only content pixels let that wash
    /// through as a ghost of the print even when the print's solid
    /// part was cut correctly. The kept set is then dilated by 2 px
    /// inside the visible range, so the subject's own soft silhouette
    /// edge — whose depth grades below the weak bound where the
    /// depth map blurs — survives intact. Verified on a model car in
    /// front of its printed box (band 0.14): visible print residue
    /// 14,197 → ~300 px, the car's content pixels unchanged.
    /// </summary>
    private static void CutMaskByDepth(byte[] mask, float[] depth, int w, int h, float band)
    {
        const int contentThreshold = 128;
        const int visibleThreshold = 8;
        var hist = new int[256];
        var total = 0;
        for (var i = 0; i < w * h; i++)
        {
            if (mask[i] <= contentThreshold) continue;
            hist[Math.Clamp((int)(depth[i] * 255f), 0, 255)]++;
            total++;
        }
        if (total == 0) return;

        // Otsu: the split that maximizes between-class variance.
        long sumAll = 0;
        for (var b = 0; b < 256; b++) sumAll += (long)b * hist[b];
        long count0 = 0, sum0 = 0;
        var bestVar = -1.0;
        var otsu = 255;
        for (var b = 0; b < 256; b++)
        {
            count0 += hist[b];
            sum0 += (long)b * hist[b];
            var count1 = total - count0;
            if (count0 == 0 || count1 == 0) continue;
            var mean0 = (double)sum0 / count0;
            var mean1 = (double)(sumAll - sum0) / count1;
            var variance = (double)count0 * count1 * (mean0 - mean1) * (mean0 - mean1);
            if (variance > bestVar) { bestVar = variance; otsu = b; }
        }
        var strongThr = otsu / 255f;
        var weakThr = Math.Max(0f, strongThr - band);

        // Label the weak region (union-find, same scheme as
        // LargestComponentBox) and note which components hold a
        // strong (certainly-near) pixel.
        var labels = new int[w * h];
        var parent = new List<int> { 0 };
        int Find(int v)
        {
            while (parent[v] != v) { parent[v] = parent[parent[v]]; v = parent[v]; }
            return v;
        }
        bool IsWeak(int idx) => mask[idx] > visibleThreshold && depth[idx] >= weakThr;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var idx = y * w + x;
            if (!IsWeak(idx)) continue;
            var left = x > 0 ? labels[idx - 1] : 0;
            var top = y > 0 ? labels[idx - w] : 0;
            if (left == 0 && top == 0)
            {
                labels[idx] = parent.Count;
                parent.Add(parent.Count);
            }
            else if (left != 0 && top != 0)
            {
                var rl = Find(left); var rt = Find(top);
                if (rl != rt) parent[Math.Max(rl, rt)] = Math.Min(rl, rt);
                labels[idx] = Math.Min(rl, rt);
            }
            else labels[idx] = left != 0 ? left : top;
        }
        var hasStrong = new HashSet<int>();
        for (var i = 0; i < w * h; i++)
        {
            if (labels[i] == 0) continue;
            if (mask[i] > contentThreshold && depth[i] >= strongThr)
                hasStrong.Add(Find(labels[i]));
        }
        if (hasStrong.Count == 0) return; // no confident core: keep the mask as-is
        var kept = new bool[w * h];
        for (var i = 0; i < w * h; i++)
            kept[i] = labels[i] != 0 && hasStrong.Contains(Find(labels[i]));
        // Dilate by 2 px inside the visible range: the subject's
        // soft silhouette edge survives, the print's broad faint
        // wash (tens of px across) does not come back.
        for (var pass = 0; pass < 2; pass++)
        {
            var grown = (bool[])kept.Clone();
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var idx = y * w + x;
                if (kept[idx] || mask[idx] <= visibleThreshold) continue;
                if ((x > 0 && kept[idx - 1]) || (x < w - 1 && kept[idx + 1]) ||
                    (y > 0 && kept[idx - w]) || (y < h - 1 && kept[idx + w]))
                    grown[idx] = true;
            }
            kept = grown;
        }
        for (var i = 0; i < w * h; i++)
            if (!kept[i]) mask[i] = 0;
    }
}
