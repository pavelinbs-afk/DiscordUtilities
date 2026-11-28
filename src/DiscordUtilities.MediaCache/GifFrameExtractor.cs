using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace DiscordUtilities.MediaCache;

public static class GifFrameExtractor
{
    /// <summary>
    /// Достаёт до maxFrames кадров (равномерно по анимации) как PNG-байты для OCR.
    /// </summary>
    public static IReadOnlyList<byte[]> ExtractPngFrames(byte[] imageBytes, int maxFrames = 3)
    {
        maxFrames = Math.Clamp(maxFrames, 1, 8);
        var frames = new List<byte[]>();

        try
        {
            using var image = Image.Load<Rgba32>(imageBytes);
            var frameCount = image.Frames.Count;
            if (frameCount <= 0)
                return frames;

            // Уменьшаем слишком большие кадры — OCR быстрее и стабильнее.
            const int maxSide = 960;
            if (image.Width > maxSide || image.Height > maxSide)
            {
                image.Mutate(x => x.Resize(new ResizeOptions
                {
                    Mode = ResizeMode.Max,
                    Size = new Size(maxSide, maxSide)
                }));
            }

            var indices = PickFrameIndices(frameCount, maxFrames);
            var encoder = new PngEncoder();

            foreach (var index in indices)
            {
                using var frameImage = image.Frames.CloneFrame(index);
                using var ms = new MemoryStream();
                frameImage.Save(ms, encoder);
                frames.Add(ms.ToArray());
            }
        }
        catch
        {
            // не картинка / битый файл
        }

        return frames;
    }

    private static List<int> PickFrameIndices(int frameCount, int maxFrames)
    {
        if (frameCount <= maxFrames)
            return Enumerable.Range(0, frameCount).ToList();

        var result = new List<int>(maxFrames);
        for (var i = 0; i < maxFrames; i++)
        {
            var idx = (int)Math.Round(i * (frameCount - 1) / (double)(maxFrames - 1));
            if (result.Count == 0 || result[^1] != idx)
                result.Add(idx);
        }

        return result;
    }
}
