using Microsoft.ML.OnnxRuntime.Tensors;

namespace ShowcaseImageFinisher;

/// <summary>
/// Relative depth estimation with Depth Anything V2 Small (ONNX,
/// Apache-2.0), used by the "nearest subject only" finish option.
///
/// Why depth: a background remover cannot tell a real object from a
/// picture of one printed on a flat backdrop (e.g. the artwork on a
/// product box behind the item). The print merges into the subject's
/// mask as one blob, so component filters cannot separate them. The
/// backdrop is a plane, though: the print sits at the backdrop's
/// depth while the real subject stands in front of it, and depth
/// separates the two cleanly.
/// </summary>
public static class DepthEstimator
{
    private const int Size = 518; // the model's native input size
    private static readonly float[] Mean = { 0.485f, 0.456f, 0.406f };
    private static readonly float[] Std = { 0.229f, 0.224f, 0.225f };

    /// <summary>
    /// Estimates depth for flat RGB triplets (w*h*3). Returns w*h
    /// floats normalized to 0..1 over the whole image; larger means
    /// nearer to the camera.
    /// </summary>
    public static float[] PredictDepth(string modelPath, byte[] flatRgb, int w, int h)
    {
        var small = BgRemover.ResizeRgb(flatRgb, w, h, Size, Size);
        var plane = Size * Size;
        var data = new float[3 * plane];
        for (var c = 0; c < 3; c++)
        for (var i = 0; i < plane; i++)
            data[c * plane + i] = (small[i * 3 + c] / 255f - Mean[c]) / Std[c];

        var tensor = new DenseTensor<float>(data, new[] { 1, 3, Size, Size });
        var session = BgRemover.GetSession(modelPath);
        var input = Microsoft.ML.OnnxRuntime.NamedOnnxValue.CreateFromTensor(
            session.InputMetadata.Keys.First(), tensor);
        using var results = session.Run(new[] { input });
        var output = results.First().AsTensor<float>();
        if (output.Dimensions.Length != 3 && output.Dimensions.Length != 4)
            throw new InvalidOperationException(
                $"深度モデルの出力形式が想定と異なります (shape: {string.Join("x", output.Dimensions.ToArray())})");

        var depthSmall = new float[plane];
        var mn = float.MaxValue;
        var mx = float.MinValue;
        for (var i = 0; i < plane; i++)
        {
            var v = output.Dimensions.Length == 4
                ? output[0, 0, i / Size, i % Size]
                : output[0, i / Size, i % Size];
            depthSmall[i] = v;
            if (v < mn) mn = v;
            if (v > mx) mx = v;
        }
        var range = Math.Max(mx - mn, 1e-6f);
        for (var i = 0; i < plane; i++)
            depthSmall[i] = (depthSmall[i] - mn) / range;
        return ResizeFloat(depthSmall, Size, Size, w, h);
    }

    /// <summary>Bilinear resize of a single-channel float map.</summary>
    private static float[] ResizeFloat(float[] src, int w, int h, int nw, int nh)
    {
        var dst = new float[nw * nh];
        for (var y = 0; y < nh; y++)
        {
            var sy = (y + 0.5f) * h / nh - 0.5f;
            var y0 = Math.Clamp((int)Math.Floor(sy), 0, h - 1);
            var y1 = Math.Min(y0 + 1, h - 1);
            var fy = Math.Clamp(sy - y0, 0f, 1f);
            for (var x = 0; x < nw; x++)
            {
                var sx = (x + 0.5f) * w / nw - 0.5f;
                var x0 = Math.Clamp((int)Math.Floor(sx), 0, w - 1);
                var x1 = Math.Min(x0 + 1, w - 1);
                var fx = Math.Clamp(sx - x0, 0f, 1f);
                var top = src[y0 * w + x0] * (1 - fx) + src[y0 * w + x1] * fx;
                var bottom = src[y1 * w + x0] * (1 - fx) + src[y1 * w + x1] * fx;
                dst[y * nw + x] = top * (1 - fy) + bottom * fy;
            }
        }
        return dst;
    }
}
