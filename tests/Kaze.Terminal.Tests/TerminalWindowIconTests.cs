namespace Kaze.Terminal.Tests;

public sealed class TerminalWindowIconTests
{
    [Fact]
    public void EmbeddedApplicationIconProvidesRgbaImagesAtDesktopSizes()
    {
        var images = TerminalWindowIcon.Images;
        Assert.Same(images, TerminalWindowIcon.Images);
        Assert.Equal(new[] { 16, 32, 48, 64, 128, 256 }, images.Select(image => image.Width));
        foreach (var image in images)
        {
            Assert.Equal(image.Width, image.Height);
            Assert.Equal(image.Width * image.Height * 4, image.Pixels.Length);
            var pixels = image.Pixels.Span;
            var opaque = false;
            var colors = new HashSet<uint>();
            for (var index = 0; index < pixels.Length; index += 4)
            {
                if (pixels[index + 3] == 255) opaque = true;
                colors.Add(((uint)pixels[index] << 16) | ((uint)pixels[index + 1] << 8) | pixels[index + 2]);
            }
            Assert.True(opaque);
            Assert.True(colors.Count > 1);
        }
    }
}
